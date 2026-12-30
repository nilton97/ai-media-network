namespace AIMediaNetwork.Application.Agents;

public static class AgentKeys
{
    public const string Research = "research";
    public const string FactChecker = "fact-checker";
    public const string Editorial = "editorial-strategist";
    public const string Character = "character";
    public const string DialogueWriter = "dialogue-writer";
    public const string Scriptwriter = "scriptwriter";
    public const string ScriptReviewer = "script-reviewer";
}

/// <summary>Um modelo real às vezes esquece campos. O que falta volta para trás com o motivo, em vez de rebentar mais à frente.</summary>
public interface IAgentOutput { string? Missing(); }

public record ResearchOutput(List<ResearchClaim> Claims) : IAgentOutput
{
    public string? Missing() => Claims is null || Claims.Any(c => string.IsNullOrWhiteSpace(c?.Text)) ? "falta claims, ou text numa das claims" : null;
}
public record ResearchClaim(string Text, bool IsAboutPerson, List<ResearchEvidence>? Evidence);
public record ResearchEvidence(string Url, string Excerpt);

public record FactCheckOutput(List<FactVerdict> Verdicts) : IAgentOutput { public string? Missing() => Verdicts is null ? "falta verdicts" : null; }
public record FactVerdict(int Index, string? Verdict, string? Reason);

public record EditorialOutput(string Title, string Angle, List<string> Questions) : IAgentOutput
{
    public string? Missing() => string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Angle) || Questions is null ? "faltam title, angle ou questions" : null;
}

public record TurnOutput(string Text, List<int>? Claims);
public record DialogueWriterOutput(List<SpokenTurn> Turns) : IAgentOutput { public string? Missing() => Turns is null || Turns.Any(t => t?.Speaker is null || t.Text is null) ? "falta turns, ou speaker e text numa das falas" : null; }
public record SpokenTurn(string Speaker, string Text, List<int>? Claims);

public record ScriptOutput(string Title, string? Description, List<string>? Tags, List<ScriptLineOutput> Lines, Dictionary<string, TranslationOutput>? Translations) : IAgentOutput
{
    public string? Missing() => string.IsNullOrWhiteSpace(Title) || Lines is null || Lines.Any(l => l?.Speaker is null || string.IsNullOrWhiteSpace(l.Text)) ? "faltam title ou lines, ou speaker e text numa das falas" : null;
}
public record ScriptLineOutput(string Speaker, string Text, List<int>? Claims, VisualOutput? Visual);
public record VisualOutput(string Kind, string? Heading, List<string>? Items, string? Prompt);
public record TranslationOutput(string? Title, string? Description);

public record ScriptReviewOutput(List<ScriptIssue> Issues) : IAgentOutput { public string? Missing() => Issues is null ? "falta issues" : null; }
public record ScriptIssue(int Line, string Problem, bool Serious);
