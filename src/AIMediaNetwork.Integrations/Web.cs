using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;

namespace AIMediaNetwork.Integrations;

/// <summary>
/// Pedidos a endereços vindos de fora. Só aceita HTTPS e liga-se apenas a IP públicos,
/// verificados no momento da ligação, para que um feed não consiga alcançar a rede interna.
/// </summary>
public static class SafeHttp
{
    public const int MaxBytes = 3_000_000;

    public static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = true, MaxAutomaticRedirections = 5, AutomaticDecompression = DecompressionMethods.All, UseProxy = false,
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            var address = addresses.FirstOrDefault(IsPublic) ?? throw new HttpRequestException("O endereço não é público.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(address, context.DnsEndPoint.Port, ct); return new NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        }
    };

    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // Só 2000::/3 é público, menos os intervalos que embrulham IPv4.
            var v6 = ip.GetAddressBytes();
            return (v6[0] & 0xE0) == 0x20 && !(v6[0] == 0x20 && v6[1] == 0x02) && !(v6[0] == 0x20 && v6[1] == 0x01 && v6[2] == 0 && v6[3] == 0);
        }
        var b = ip.GetAddressBytes();
        return !(b[0] is 0 or 10 or 127 || b[0] >= 224 || (b[0] == 100 && b[1] is >= 64 and <= 127) || (b[0] == 169 && b[1] == 254) ||
                 (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 192 && b[1] == 0) || (b[0] == 198 && b[1] is 18 or 19));
    }

    public static async Task<string> GetAsync(HttpClient http, string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new DomainException("Só são aceites endereços HTTPS.");
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) throw new DomainException("O endereço redirecionou para uma ligação sem HTTPS.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBytes) throw new DomainException("A página é demasiado grande.");
        }
        buffer.Position = 0;
        using var reader = new StreamReader(buffer, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(ct);
    }
}

public partial class FeedReader(HttpClient http) : IFeedReader
{
    public async Task<IReadOnlyList<FeedItem>> ReadAsync(string url, CancellationToken ct) => Parse(await SafeHttp.GetAsync(http, url, ct));

    public static IReadOnlyList<FeedItem> Parse(string xml)
    {
        XDocument document;
        using (var reader = XmlReader.Create(new StringReader(xml.TrimStart()), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }))
            document = XDocument.Load(reader);
        return document.Descendants().Where(e => e.Name.LocalName is "item" or "entry").Select(e =>
        {
            string Value(params string[] names) => names.Select(n => e.Elements().FirstOrDefault(c => c.Name.LocalName == n)?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
            var link = e.Elements().Where(c => c.Name.LocalName == "link").Select(c => c.Attribute("href") is { } h && (c.Attribute("rel")?.Value ?? "alternate") == "alternate" ? h.Value : c.Value).FirstOrDefault(v => v != "") ?? "";
            DateTimeOffset? date = DateTimeOffset.TryParse(Value("pubDate", "published", "updated", "date"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.ToUniversalTime() : null;
            return new FeedItem(PageReader.Clean(Value("title")), link.Trim(), PageReader.Clean(Value("description", "summary", "content")), date);
        }).Where(i => i.Title != "" && i.Url.StartsWith("https://")).Take(100).ToList();
    }
}

public partial class PageReader(HttpClient http) : IPageReader
{
    public async Task<string> ReadTextAsync(string url, CancellationToken ct) => Extract(await SafeHttp.GetAsync(http, url, ct));

    /// <summary>Fica com os parágrafos do artigo e deita fora menus, scripts e rodapés.</summary>
    public static string Extract(string html)
    {
        html = Noise().Replace(html, " ");
        var article = Article().Match(html);
        var source = article.Success ? article.Value : html;
        var paragraphs = Paragraph().Matches(source).Select(m => Clean(m.Groups[1].Value)).Where(p => p.Length > 40).ToList();
        return paragraphs.Count > 0 ? string.Join('\n', paragraphs) : Clean(source);
    }

    public static string Clean(string html) => Space().Replace(WebUtility.HtmlDecode(Tag().Replace(WebUtility.HtmlDecode(html), " ")), " ").Trim();

    [GeneratedRegex(@"<(script|style|nav|header|footer|aside|form|noscript)\b.*?</\1>|<!--.*?-->", RegexOptions.Singleline | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Noise();
    [GeneratedRegex(@"<article\b.*?</article>", RegexOptions.Singleline | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Article();
    [GeneratedRegex(@"<p\b[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Paragraph();
    [GeneratedRegex("<[^>]+>", RegexOptions.None, 2000)]
    private static partial Regex Tag();
    [GeneratedRegex(@"\s+", RegexOptions.None, 2000)]
    private static partial Regex Space();
}
