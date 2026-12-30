using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using Microsoft.Extensions.Configuration;

namespace AIMediaNetwork.AI;

/// <summary>Base comum: envia JSON, separa falhas temporárias de definitivas e nunca expõe a chave.</summary>
public abstract class HttpTextModel(HttpClient http, IConfiguration configuration) : ITextModel
{
    public abstract AiProviderKind Provider { get; }
    protected string ApiKey => configuration[$"AI:{Provider}:ApiKey"] ?? "";
    public bool IsConfigured => ApiKey != "";

    public async Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken ct)
    {
        using var message = Build(request);
        HttpResponseMessage response;
        try { response = await http.SendAsync(message, ct); }
        catch (HttpRequestException ex) { throw new TransientException($"{Provider} não respondeu.", ex); }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var text = $"{Provider} respondeu {(int)response.StatusCode}: {(body.Length > 300 ? body[..300] : body)}";
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    // Um limite diário não passa com alguns segundos de espera.
                    if (body.Contains("PerDay", StringComparison.OrdinalIgnoreCase))
                        throw new ModelUnavailableException($"O limite diário do modelo {request.Model} acabou. Repete a etapa amanhã ou ativa a faturação na conta do fornecedor.");
                    throw new RateLimitException(text);
                }
                if (response.StatusCode is HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500) throw new TransientException(text);
                if (response.StatusCode == HttpStatusCode.NotFound) throw new ModelUnavailableException($"O modelo {request.Model} não está disponível nesta conta. {text}");
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new DomainException($"A chave do {Provider} foi recusada. Confirma-a no ficheiro .env. {text}");
                throw new DomainException(text);
            }
            using var json = JsonDocument.Parse(body);
            return Read(json.RootElement);
        }
    }

    protected abstract HttpRequestMessage Build(ModelRequest request);
    protected abstract ModelReply Read(JsonElement root);

    protected static HttpRequestMessage Post(string url, object body) =>
        new(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}

/// <summary>Formato "chat completions", usado pela OpenAI e pela xAI.</summary>
public abstract class ChatCompletionsModel(HttpClient http, IConfiguration configuration, string baseUrl, string tokenField) : HttpTextModel(http, configuration)
{
    protected override HttpRequestMessage Build(ModelRequest r)
    {
        var message = Post($"{baseUrl}/v1/chat/completions", new Dictionary<string, object>
        {
            ["model"] = r.Model,
            ["messages"] = new object[] { new { role = "system", content = r.SystemPrompt }, new { role = "user", content = r.UserPrompt } },
            ["response_format"] = new { type = "json_object" },
            [tokenField] = r.MaxOutputTokens
        });
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
        return message;
    }

    protected override ModelReply Read(JsonElement root) => new(
        root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "",
        root.GetProperty("usage").GetProperty("prompt_tokens").GetInt32(), root.GetProperty("usage").GetProperty("completion_tokens").GetInt32());
}

public class OpenAiModel(HttpClient http, IConfiguration configuration) : ChatCompletionsModel(http, configuration, "https://api.openai.com", "max_completion_tokens")
{
    public override AiProviderKind Provider => AiProviderKind.OpenAI;
}

public class XaiModel(HttpClient http, IConfiguration configuration) : ChatCompletionsModel(http, configuration, "https://api.x.ai", "max_tokens")
{
    public override AiProviderKind Provider => AiProviderKind.XAI;
}

public class AnthropicModel(HttpClient http, IConfiguration configuration) : HttpTextModel(http, configuration)
{
    public override AiProviderKind Provider => AiProviderKind.Anthropic;

    protected override HttpRequestMessage Build(ModelRequest r)
    {
        var message = Post("https://api.anthropic.com/v1/messages", new { model = r.Model, max_tokens = r.MaxOutputTokens, system = r.SystemPrompt, messages = new[] { new { role = "user", content = r.UserPrompt } } });
        message.Headers.Add("x-api-key", ApiKey);
        message.Headers.Add("anthropic-version", "2023-06-01");
        return message;
    }

    protected override ModelReply Read(JsonElement root) => new(
        string.Concat(root.GetProperty("content").EnumerateArray().Where(c => c.GetProperty("type").GetString() == "text").Select(c => c.GetProperty("text").GetString())),
        root.GetProperty("usage").GetProperty("input_tokens").GetInt32(), root.GetProperty("usage").GetProperty("output_tokens").GetInt32());
}

public class GeminiModel(HttpClient http, IConfiguration configuration) : HttpTextModel(http, configuration)
{
    public override AiProviderKind Provider => AiProviderKind.Gemini;

    protected override HttpRequestMessage Build(ModelRequest r)
    {
        var message = Post($"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(r.Model)}:generateContent", new
        {
            systemInstruction = new { parts = new[] { new { text = r.SystemPrompt } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = r.UserPrompt } } } },
            generationConfig = new { responseMimeType = "application/json", maxOutputTokens = r.MaxOutputTokens }
        });
        message.Headers.Add("x-goog-api-key", ApiKey);
        return message;
    }

    protected override ModelReply Read(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0 || !candidates[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts))
        {
            // Sem texto há três casos bem diferentes: bloqueio, limite de tokens gasto a raciocinar, ou resposta vazia.
            var reason = root.TryGetProperty("promptFeedback", out var f) && f.TryGetProperty("blockReason", out var b) ? b.GetString()
                : candidates.ValueKind == JsonValueKind.Array && candidates.GetArrayLength() > 0 && candidates[0].TryGetProperty("finishReason", out var why) ? why.GetString() : null;
            throw reason switch
            {
                null or "STOP" => new TransientException("O Gemini devolveu uma resposta vazia."),
                "MAX_TOKENS" => new DomainException("O Gemini gastou o limite de tokens antes de escrever a resposta. Aumenta o limite desse agente em Avançado, Agentes."),
                _ => new DomainException($"O Gemini recusou o pedido ({reason}). Experimenta outro tema.")
            };
        }
        var usage = root.GetProperty("usageMetadata");
        var output = (usage.TryGetProperty("candidatesTokenCount", out var c) ? c.GetInt32() : 0) + (usage.TryGetProperty("thoughtsTokenCount", out var t) ? t.GetInt32() : 0);
        return new(string.Concat(parts.EnumerateArray().Select(p => p.TryGetProperty("text", out var x) ? x.GetString() : "")), usage.GetProperty("promptTokenCount").GetInt32(), output);
    }
}
