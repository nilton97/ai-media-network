using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using Microsoft.Extensions.Configuration;

namespace AIMediaNetwork.Integrations;

public record OAuthTokens(string AccessToken, string? RefreshToken);
public record YouTubeChannelInfo(string Id, string Title);

/// <summary>
/// YouTube Data API v3 e Analytics API v2 por HTTP. O vídeo entra sempre como privado; com data marcada,
/// é o YouTube que o torna público. Antes de repetir um envio, procura o vídeo que já lá possa estar.
/// </summary>
public class YouTubeClient(HttpClient http, IConfiguration configuration, ISecretProtector secrets) : IVideoPublisher
{
    public static readonly string[] Scopes =
    [
        "https://www.googleapis.com/auth/youtube.upload", "https://www.googleapis.com/auth/youtube.force-ssl", "https://www.googleapis.com/auth/yt-analytics.readonly"
    ];

    private string ClientId => configuration["YouTube:ClientId"] ?? throw new DomainException("Falta YouTube:ClientId.");
    private string ClientSecret => configuration["YouTube:ClientSecret"] ?? throw new DomainException("Falta YouTube:ClientSecret.");

    public string AuthorizationUrl(string redirectUri, string state) => "https://accounts.google.com/o/oauth2/v2/auth?" + string.Join('&', new Dictionary<string, string>
    {
        ["client_id"] = ClientId, ["redirect_uri"] = redirectUri, ["response_type"] = "code", ["scope"] = string.Join(' ', Scopes),
        ["access_type"] = "offline", ["prompt"] = "consent", ["state"] = state
    }.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

    public Task<OAuthTokens> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct) =>
        TokenAsync(new() { ["code"] = code, ["redirect_uri"] = redirectUri, ["grant_type"] = "authorization_code" }, ct);

    public async Task<YouTubeChannelInfo> GetOwnChannelAsync(string accessToken, CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Get, "https://www.googleapis.com/youtube/v3/channels?part=snippet&mine=true", accessToken, null, ct);
        var item = json["items"]?.AsArray().FirstOrDefault() ?? throw new DomainException("Esta conta Google não tem um canal YouTube.");
        return new(item["id"]!.GetValue<string>(), item["snippet"]!["title"]!.GetValue<string>());
    }

    public async Task<PublishResult> PublishAsync(PlatformAccount account, PublishRequest r, CancellationToken ct)
    {
        if (r.PublishAt is not null && r.PublishAt <= DateTimeOffset.UtcNow.AddMinutes(5)) throw new DomainException("A hora de publicação já passou. O YouTube publicaria de imediato.");
        var token = await AccessTokenAsync(account, ct);
        var own = await GetOwnChannelAsync(token, ct);
        if (own.Id != account.ExternalChannelId) throw new DomainException($"A conta ligada é do canal '{own.Title}', não do canal esperado. Nada foi enviado.");

        var marker = Marker(r.EpisodeId);
        var id = await FindExistingAsync(token, marker, ct) ?? await UploadAsync(token, r, marker, ct);
        if (r.ThumbnailPath is not null) await UploadFileAsync(token, $"https://www.googleapis.com/upload/youtube/v3/thumbnails/set?videoId={id}", r.ThumbnailPath, "image/jpeg", ct);
        var existing = await CaptionLanguagesAsync(token, id, ct);
        foreach (var (language, path) in r.CaptionPaths.Where(c => !existing.Contains(c.Key))) await UploadCaptionAsync(token, id, language, path, ct);
        return new(id, $"https://www.youtube.com/watch?v={id}");
    }

    public static string Marker(Guid episodeId) => $"amn{episodeId:N}";

    /// <summary>Corpo do pedido de envio. Público e sem rede, para se poder testar.</summary>
    public static JsonObject BuildVideo(PublishRequest r, string marker)
    {
        var status = new JsonObject { ["privacyStatus"] = "private", ["selfDeclaredMadeForKids"] = r.MadeForKids, ["containsSyntheticMedia"] = r.ContainsSyntheticMedia };
        if (r.PublishAt is not null) status["publishAt"] = r.PublishAt.Value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var localizations = new JsonObject();
        foreach (var (language, text) in r.Translations) localizations[language] = new JsonObject { ["title"] = Limit(text.Title, 100), ["description"] = Limit(text.Description, 4900) };
        var tags = new JsonArray(r.Tags.Select(t => (JsonNode)t).ToArray());
        tags.Add(marker);
        return new JsonObject
        {
            ["snippet"] = new JsonObject
            {
                ["title"] = Limit(r.Title, 100), ["description"] = Limit(r.Description, 4900), ["tags"] = tags, ["categoryId"] = "28",
                ["defaultLanguage"] = r.Language, ["defaultAudioLanguage"] = r.Language
            },
            ["status"] = status,
            ["localizations"] = localizations
        };
    }

    private static string Limit(string s, int max) => (s.Length > max ? s[..max] : s).Replace('<', '‹').Replace('>', '›');

    private async Task<string?> FindExistingAsync(string token, string marker, CancellationToken ct)
    {
        var channel = await SendAsync(HttpMethod.Get, "https://www.googleapis.com/youtube/v3/channels?part=contentDetails&mine=true", token, null, ct);
        var uploads = channel["items"]?[0]?["contentDetails"]?["relatedPlaylists"]?["uploads"]?.GetValue<string>();
        if (uploads is null) return null;
        JsonNode items;
        try { items = await SendAsync(HttpMethod.Get, $"https://www.googleapis.com/youtube/v3/playlistItems?part=contentDetails&maxResults=50&playlistId={uploads}", token, null, ct); }
        catch (NotFoundException) { return null; }
        var ids = items["items"]!.AsArray().Select(i => i!["contentDetails"]!["videoId"]!.GetValue<string>()).ToList();
        if (ids.Count == 0) return null;
        var videos = await SendAsync(HttpMethod.Get, $"https://www.googleapis.com/youtube/v3/videos?part=snippet&id={string.Join(',', ids)}", token, null, ct);
        return videos["items"]!.AsArray().FirstOrDefault(v => v!["snippet"]!["tags"]?.AsArray().Any(t => t!.GetValue<string>() == marker) == true)?["id"]!.GetValue<string>();
    }

    private async Task<string> UploadAsync(string token, PublishRequest r, string marker, CancellationToken ct)
    {
        await using var file = File.OpenRead(r.VideoPath);
        using var start = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status,localizations&notifySubscribers=true")
        { Content = JsonContent.Create(BuildVideo(r, marker)) };
        start.Headers.Authorization = new("Bearer", token);
        start.Headers.Add("X-Upload-Content-Length", file.Length.ToString());
        start.Headers.Add("X-Upload-Content-Type", "video/mp4");
        using var opened = await http.SendAsync(start, ct);
        await EnsureAsync(opened, ct);
        var session = opened.Headers.Location ?? throw new TransientException("O YouTube não devolveu o endereço de envio.");

        const int Chunk = 8 * 1024 * 1024;
        var buffer = new byte[Chunk];
        long offset = 0;
        for (var failures = 0; ;)
        {
            file.Position = offset;
            var size = await file.ReadAtLeastAsync(buffer, (int)Math.Min(Chunk, file.Length - offset), throwOnEndOfStream: false, ct);
            HttpResponseMessage response;
            try
            {
                using var part = new HttpRequestMessage(HttpMethod.Put, session) { Content = new ByteArrayContent(buffer, 0, size) };
                part.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
                part.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, offset + size - 1, file.Length);
                response = await http.SendAsync(part, ct);
            }
            catch (HttpRequestException) when (++failures <= 5) { offset = await ConfirmedAsync(session, file.Length, failures, ct); continue; }
            using (response)
            {
                if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
                    return (await response.Content.ReadFromJsonAsync<JsonNode>(ct))!["id"]!.GetValue<string>();
                if ((int)response.StatusCode == 308) { offset = Confirmed(response); failures = 0; continue; }
                if ((int)response.StatusCode >= 500 && ++failures <= 5) { offset = await ConfirmedAsync(session, file.Length, failures, ct); continue; }
                await EnsureAsync(response, ct);
                throw new TransientException($"Resposta inesperada do YouTube: {(int)response.StatusCode}.");
            }
        }
    }

    private async Task<long> ConfirmedAsync(Uri session, long total, int failures, CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, failures)), ct);
        using var ask = new HttpRequestMessage(HttpMethod.Put, session) { Content = new ByteArrayContent([]) };
        ask.Content.Headers.TryAddWithoutValidation("Content-Range", $"bytes */{total}");
        using var response = await http.SendAsync(ask, ct);
        // Se o envio já terminou, a etapa repete e encontra o vídeo pelo marcador.
        return (int)response.StatusCode == 308 ? Confirmed(response) : throw new TransientException("O envio foi interrompido.");
    }

    private static long Confirmed(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Range", out var values) && long.TryParse(values.First().Split('-')[^1], out var last) ? last + 1 : 0;

    private async Task<HashSet<string>> CaptionLanguagesAsync(string token, string videoId, CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Get, $"https://www.googleapis.com/youtube/v3/captions?part=snippet&videoId={videoId}", token, null, ct);
        return json["items"]!.AsArray().Where(i => i!["snippet"]!["trackKind"]?.GetValue<string>() != "asr").Select(i => i!["snippet"]!["language"]!.GetValue<string>()).ToHashSet();
    }

    private async Task UploadCaptionAsync(string token, string videoId, string language, string path, CancellationToken ct)
    {
        using var body = new MultipartContent("related");
        body.Add(JsonContent.Create(new { snippet = new { videoId, language, name = "", isDraft = false } }));
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(path, ct));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        body.Add(file);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/youtube/v3/captions?uploadType=multipart&part=snippet") { Content = body };
        request.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        await EnsureAsync(response, ct);
    }

    private async Task UploadFileAsync(string token, string url, string path, string mime, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(await File.ReadAllBytesAsync(path, ct)) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(mime);
        request.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        await EnsureAsync(response, ct);
    }

    public async Task<IReadOnlyList<DailyMetric>> ReadMetricsAsync(PlatformAccount account, string externalId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var token = await AccessTokenAsync(account, ct);
        var json = await SendAsync(HttpMethod.Get, "https://youtubeanalytics.googleapis.com/v2/reports?ids=channel==MINE&metrics=views,estimatedMinutesWatched,averageViewPercentage,subscribersGained&dimensions=day" +
            $"&filters=video=={Uri.EscapeDataString(externalId)}&startDate={from:yyyy-MM-dd}&endDate={to:yyyy-MM-dd}", token, null, ct);
        return json["rows"]?.AsArray().Select(r => new DailyMetric(DateOnly.Parse(r![0]!.GetValue<string>()), (long)r[1]!.GetValue<double>(), r[2]!.GetValue<double>(), r[3]!.GetValue<double>(), (int)r[4]!.GetValue<double>())).ToList() ?? [];
    }

    private async Task<string> AccessTokenAsync(PlatformAccount account, CancellationToken ct) =>
        (await TokenAsync(new() { ["refresh_token"] = secrets.Unprotect(account.ProtectedRefreshToken), ["grant_type"] = "refresh_token" }, ct)).AccessToken;

    private async Task<OAuthTokens> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = ClientId;
        form["client_secret"] = ClientSecret;
        using var response = await http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), ct);
        if (response.StatusCode == HttpStatusCode.BadRequest) throw new DomainException("O Google recusou a ligação. Liga a conta outra vez.");
        await EnsureAsync(response, ct);
        var json = (await response.Content.ReadFromJsonAsync<JsonNode>(ct))!;
        return new(json["access_token"]!.GetValue<string>(), json["refresh_token"]?.GetValue<string>());
    }

    private async Task<JsonNode> SendAsync(HttpMethod method, string url, string token, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        await EnsureAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<JsonNode>(ct))!;
    }

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        string reason;
        try { reason = JsonNode.Parse(body)?["error"]?["errors"]?[0]?["reason"]?.GetValue<string>() ?? ""; } catch (JsonException) { reason = ""; }
        var text = $"YouTube respondeu {(int)response.StatusCode} {reason}".Trim() + ".";
        if (response.StatusCode == HttpStatusCode.NotFound) throw new NotFoundException(text);
        if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests || reason is "rateLimitExceeded" or "backendError") throw new TransientException(text);
        throw new DomainException(reason is "quotaExceeded" or "uploadLimitExceeded" ? text + " Tenta amanhã ou pede mais quota." : text);
    }

    private sealed class NotFoundException(string message) : DomainException(message);
}
