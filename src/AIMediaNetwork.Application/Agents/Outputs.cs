namespace AIMediaNetwork.Application.Agents;

public static class AgentKeys
{
    public const string Research = "research";
    public const string FactChecker = "fact-checker";
    public const string Editorial = "editorial-strategist";
    public const string Character = "character";
    public const string Scriptwriter = "scriptwriter";
    public const string ScriptReviewer = "script-reviewer";
}

public record ResearchOutput(List<ResearchClaim> Claims);
public record ResearchClaim(string Text, bool IsAboutPerson, List<ResearchEvidence> Evidence);
public record ResearchEvidence(string Url, string Excerpt);

public record FactCheckOutput(List<FactVerdict> Verdicts);
public record FactVerdict(int Index, string Verdict, string Reason);

public record EditorialOutput(string Title, string Angle, List<string> Questions);

public record TurnOutput(string Text, List<int>? Claims);

public record ScriptOutput(string Title, string Description, List<string> Tags, List<ScriptLineOutput> Lines, Dictionary<string, TranslationOutput>? Translations);
public record ScriptLineOutput(string Speaker, string Text, List<int>? Claims, VisualOutput? Visual);
public record VisualOutput(string Kind, string? Heading, List<string>? Items, string? Prompt);
public record TranslationOutput(string Title, string Description);

public record ScriptReviewOutput(List<ScriptIssue> Issues);
public record ScriptIssue(int Line, string Problem, bool Serious);
