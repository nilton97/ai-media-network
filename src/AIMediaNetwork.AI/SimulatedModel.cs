using System.Text.Json;
using AIMediaNetwork.Application;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Application.Agents;
using AIMediaNetwork.Domain;

namespace AIMediaNetwork.AI;

/// <summary>
/// Modelo SIMULADO para desenvolvimento e testes, sem chaves nem custos. Não é IA: recorta e reorganiza as próprias fontes.
/// Um episódio que passe por aqui fica marcado e o sistema recusa publicá-lo no YouTube.
/// </summary>
public class SimulatedModel : ITextModel
{
    public AiProviderKind Provider => AiProviderKind.Simulated;
    public bool IsConfigured => true;

    public Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken ct)
    {
        using var json = JsonDocument.Parse(request.UserPrompt[request.UserPrompt.IndexOf('{')..(request.UserPrompt.LastIndexOf('}') + 1)]);
        var d = json.RootElement;
        object output = request.AgentKey switch
        {
            AgentKeys.Research => Research(d),
            AgentKeys.FactChecker => new FactCheckOutput(d.GetProperty("claims").EnumerateArray().Select(c => new FactVerdict(c.GetProperty("index").GetInt32(), "Supported", "Excerto igual à afirmação (simulado).")).ToList()),
            AgentKeys.Editorial => Editorial(d),
            AgentKeys.Character => Turn(d),
            AgentKeys.DialogueWriter => Conversation(d),
            AgentKeys.Scriptwriter => Script(d),
            AgentKeys.ScriptReviewer => new ScriptReviewOutput([]),
            _ => throw new DomainException($"O modelo simulado não conhece o agente '{request.AgentKey}'.")
        };
        var text = JsonSerializer.Serialize(output, Json.Options);
        return Task.FromResult(new ModelReply(text, request.UserPrompt.Length / 4, text.Length / 4));
    }

    private static ResearchOutput Research(JsonElement d)
    {
        var claims = new List<ResearchClaim>();
        foreach (var doc in d.GetProperty("documents").EnumerateArray())
        {
            var url = doc.GetProperty("url").GetString()!;
            foreach (var s in Sentences(doc.GetProperty("text").GetString()!).Take(4)) claims.Add(new(s, false, [new(url, s)]));
        }
        if (claims.Count == 0) foreach (var s in Sentences(d.GetProperty("summary").GetString()!).Take(4)) claims.Add(new(s, false, []));
        return new(claims.Take(8).ToList());
    }

    private static EditorialOutput Editorial(JsonElement d)
    {
        var topic = d.GetProperty("topic").GetString()!;
        return new(topic.Length > 70 ? topic[..70] : topic, $"O que muda para as pessoas com: {topic}", ["O que aconteceu?", "Porque é que isto importa?", "O que falta saber?"]);
    }

    private static TurnOutput Turn(JsonElement d)
    {
        var claims = d.GetProperty("claims").EnumerateArray().Select(c => c.GetProperty("text").GetString()!).ToList();
        return Say(claims, d.GetProperty("lastTurns").GetArrayLength(), d.GetProperty("round").GetInt32());
    }

    private static DialogueWriterOutput Conversation(JsonElement d)
    {
        var claims = d.GetProperty("claims").EnumerateArray().Select(c => c.GetProperty("text").GetString()!).ToList();
        var cast = d.GetProperty("cast").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).ToList();
        return new(Enumerable.Range(0, d.GetProperty("rounds").GetInt32() * cast.Count).Select(i =>
        {
            var turn = Say(claims, Math.Min(i, 6), i / cast.Count + 1);
            return new SpokenTurn(cast[i % cast.Count], turn.Text, turn.Claims);
        }).ToList());
    }

    private static TurnOutput Say(List<string> claims, int done, int round)
    {
        var index = Math.Min(claims.Count - 1, done == 0 ? 0 : (round - 1) * 2 + done % 2);
        var words = claims[index].Split(' ').Take(40);
        return new($"{string.Join(' ', words).TrimEnd('.')}. {Closers[(round * 2 + done) % Closers.Length]}", [index]);
    }

    private static readonly string[] Closers =
        ["E isso muda a conversa.", "Parece simples, mas não é.", "Guarda este dado.", "Aqui está o ponto difícil.", "Ainda há perguntas em aberto.", "Quem ganha com isto?"];

    private static ScriptOutput Script(JsonElement d)
    {
        var title = d.GetProperty("title").GetString()!;
        var turns = d.GetProperty("dialogue").GetProperty("turns").EnumerateArray().ToList();
        var lines = turns.Select((t, i) => new ScriptLineOutput(t.GetProperty("speaker").GetString()!, t.GetProperty("text").GetString()!,
            t.GetProperty("claims").EnumerateArray().Select(c => c.GetInt32()).ToList(),
            i == 2 ? new VisualOutput("Card", "Em resumo", turns.Take(3).Select(x => Shorten(x.GetProperty("text").GetString()!)).ToList(), null) : new VisualOutput("Studio", null, null, null))).ToList();
        lines.Add(new(lines[0].Speaker, "E tu, o que achas? Conta-nos nos comentários.", [], new VisualOutput("Studio", null, null, null)));
        return new(title, $"{title}\n\nTexto gerado pelo modelo simulado.", ["simulado"], lines, new() { ["en"] = new($"[EN] {title}", "Simulated translation."), ["es"] = new($"[ES] {title}", "Traducción simulada.") });
    }

    private static IEnumerable<string> Sentences(string text) =>
        text.Split(['.', '!', '?', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(s => s.Split(' ').Length is >= 5 and <= 45).Select(s => s + ".");

    private static string Shorten(string text)
    {
        var words = text.Split(' ');
        return words.Length <= 7 ? text : string.Join(' ', words.Take(7)) + "…";
    }
}
