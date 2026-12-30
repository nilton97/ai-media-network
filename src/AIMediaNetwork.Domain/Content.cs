namespace AIMediaNetwork.Domain;

public class Topic : Entity
{
    public Guid NicheId { get; set; }
    public Niche? Niche { get; set; }
    public required string Title { get; set; }
    public string Summary { get; set; } = "";
    public List<TopicSource> Sources { get; set; } = [];
    public double Relevance { get; set; }
    public double Freshness { get; set; }
    public double Confidence { get; set; }
    public double Score { get; set; }
    /// <summary>Assinatura do título normalizado. Evita guardar o mesmo tema duas vezes.</summary>
    public required string Fingerprint { get; set; }
    public TopicStatus Status { get; set; } = TopicStatus.New;
}

public record TopicSource(string Url, string Title, DateTimeOffset? PublishedAt);

public class Episode : Entity
{
    public Guid ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public Guid ProgramId { get; set; }
    public TvProgram? Program { get; set; }
    public Guid TopicId { get; set; }
    public Topic? Topic { get; set; }
    /// <summary>Preenchido quando o episódio reutiliza outro noutro canal.</summary>
    public Guid? SourceEpisodeId { get; set; }
    public required string Title { get; set; }
    public string Angle { get; set; } = "";
    /// <summary>Perspetiva própria, escrita por uma pessoa. Sem ela o guião não é aprovado.</summary>
    public string AuthorNote { get; set; } = "";
    public DateTimeOffset? PublishAt { get; set; }
    public EpisodeStatus Status { get; set; } = EpisodeStatus.InProduction;
    public bool? ContainsSyntheticMedia { get; set; }
    public bool? MadeForKids { get; set; }
    /// <summary>Verdadeiro se alguma etapa usou um modelo simulado. Impede a publicação real.</summary>
    public bool UsedSimulation { get; set; }
    /// <summary>Criado com um clique: o guião segue sem parar e a pessoa só aprova o vídeo.</summary>
    public bool IsAutomatic { get; set; }
    public List<Claim> Claims { get; set; } = [];
    public List<ScriptVersion> Scripts { get; set; } = [];
    public List<MediaAsset> Assets { get; set; } = [];
    public uint Version { get; set; }
}

public class Claim : Entity
{
    public Guid EpisodeId { get; set; }
    public required string Text { get; set; }
    public bool IsAboutPerson { get; set; }
    public ClaimVerdict Verdict { get; set; } = ClaimVerdict.Unverified;
    public string Reason { get; set; } = "";
    public List<Evidence> Evidence { get; set; } = [];
}

public record Evidence(string Url, string Excerpt);

public class ScriptVersion : Entity
{
    public Guid EpisodeId { get; set; }
    public int Number { get; set; }
    public required string Title { get; set; }
    public string Description { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public List<ScriptLine> Lines { get; set; } = [];
    public Dictionary<string, LocalizedText> Translations { get; set; } = [];
    public bool IsApproved { get; set; }
    public string CreatedBy { get; set; } = "agente";

    public string PlainText => string.Join('\n', Lines.Select(l => l.Text));
    public int WordCount => Lines.Sum(l => TextTools.WordCount(l.Text));
}

public record ScriptLine(string Speaker, string Text, List<Guid> ClaimIds, Visual Visual);

public record Visual(VisualKind Kind, string Heading = "", List<string>? Items = null, string Prompt = "")
{
    public static readonly Visual Studio = new(VisualKind.Studio);
}

public record LocalizedText(string Title, string Description);

public class MediaAsset : Entity
{
    public Guid EpisodeId { get; set; }
    public required string Kind { get; set; }
    public required string StoragePath { get; set; }
    public string Origin { get; set; } = "";
    public string License { get; set; } = "";
    public string MimeType { get; set; } = "";
    public MediaProbe? Probe { get; set; }
}

public record MediaProbe(int Width, int Height, double Fps, double DurationSeconds, bool HasAudio, double? LoudnessLufs, int SubtitleCount);

public class QualityCheck : Entity
{
    public Guid EpisodeId { get; set; }
    public Guid StepId { get; set; }
    public required string Rule { get; set; }
    public bool Passed { get; set; }
    public bool IsBlocking { get; set; }
    public string Detail { get; set; } = "";
}

public class PublishingJob : Entity
{
    public Guid EpisodeId { get; set; }
    public Episode? Episode { get; set; }
    public Guid? PlatformAccountId { get; set; }
    public string Format { get; set; } = "longo";
    public PublishingStatus Status { get; set; } = PublishingStatus.Pending;
    public DateTimeOffset? PublishAt { get; set; }
    public string ExternalId { get; set; } = "";
    public string Url { get; set; } = "";
    public string Error { get; set; } = "";
}

public class VideoMetric : Entity
{
    public Guid PublishingJobId { get; set; }
    public PublishingJob? PublishingJob { get; set; }
    public DateOnly Day { get; set; }
    public long Views { get; set; }
    public double MinutesWatched { get; set; }
    public double AverageViewPercentage { get; set; }
    public int SubscribersGained { get; set; }
}
