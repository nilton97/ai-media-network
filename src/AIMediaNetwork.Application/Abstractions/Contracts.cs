using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.Application.Abstractions;

public interface IAppDb
{
    DbSet<Network> Networks { get; }
    DbSet<Brand> Brands { get; }
    DbSet<Niche> Niches { get; }
    DbSet<Channel> Channels { get; }
    DbSet<TvProgram> Programs { get; }
    DbSet<ChannelProgram> ChannelPrograms { get; }
    DbSet<ProgramCharacter> ProgramCharacters { get; }
    DbSet<ProgramSlot> Slots { get; }
    DbSet<PlatformAccount> PlatformAccounts { get; }
    DbSet<AppUser> Users { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<Topic> Topics { get; }
    DbSet<Episode> Episodes { get; }
    DbSet<Claim> Claims { get; }
    DbSet<ScriptVersion> Scripts { get; }
    DbSet<MediaAsset> Assets { get; }
    DbSet<QualityCheck> QualityChecks { get; }
    DbSet<PublishingJob> PublishingJobs { get; }
    DbSet<VideoMetric> Metrics { get; }
    DbSet<VirtualCharacter> Characters { get; }
    DbSet<AiModel> AiModels { get; }
    DbSet<AgentDefinition> Agents { get; }
    DbSet<PromptVersion> Prompts { get; }
    DbSet<AgentExecution> AgentExecutions { get; }
    DbSet<CostEntry> Costs { get; }
    DbSet<WorkflowExecution> Workflows { get; }
    DbSet<StepExecution> Steps { get; }
    DbSet<ApprovalTask> Approvals { get; }
    DbSet<WorkerDefinition> Workers { get; }
    DbSet<OutboxMessage> Outbox { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
    /// <summary>Executa tudo numa só transação: ou fica tudo gravado, ou nada.</summary>
    Task InTransactionAsync(Func<Task> work, CancellationToken ct = default);
}

public record ModelRequest(string Model, string SystemPrompt, string UserPrompt, int MaxOutputTokens, string AgentKey);

public record ModelReply(string Text, int InputTokens, int OutputTokens);

public interface ITextModel
{
    AiProviderKind Provider { get; }
    bool IsConfigured { get; }
    Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken ct);
}

public record FeedItem(string Title, string Url, string Summary, DateTimeOffset? PublishedAt);

public interface IFeedReader { Task<IReadOnlyList<FeedItem>> ReadAsync(string url, CancellationToken ct); }

public interface IPageReader { Task<string> ReadTextAsync(string url, CancellationToken ct); }

public interface IObjectStorage
{
    Task<Stream> OpenReadAsync(string path, CancellationToken ct);
    Task WriteAsync(string path, Stream content, CancellationToken ct);
    bool Exists(string path);
    /// <summary>Caminho partilhado com o serviço Python.</summary>
    string PhysicalPath(string path);
}

public record PublishRequest(
    Guid EpisodeId, string VideoPath, string? ThumbnailPath, string Title, string Description, IReadOnlyList<string> Tags,
    string Language, IReadOnlyDictionary<string, LocalizedText> Translations, IReadOnlyDictionary<string, string> CaptionPaths,
    DateTimeOffset? PublishAt, bool ContainsSyntheticMedia, bool MadeForKids);

public record PublishResult(string ExternalId, string Url);

public interface IVideoPublisher
{
    Task<PublishResult> PublishAsync(PlatformAccount account, PublishRequest request, CancellationToken ct);
    Task<IReadOnlyList<DailyMetric>> ReadMetricsAsync(PlatformAccount account, string externalId, DateOnly from, DateOnly to, CancellationToken ct);
}

public record DailyMetric(DateOnly Day, long Views, double MinutesWatched, double AverageViewPercentage, int SubscribersGained);

public interface ISecretProtector
{
    string Protect(string value);
    string Unprotect(string value);
}

/// <summary>Falha temporária: rede, limite de pedidos, serviço em baixo. A etapa volta a tentar.</summary>
public class TransientException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>O fornecedor pediu para abrandar. Vale a pena esperar um pouco e repetir o mesmo pedido.</summary>
public class RateLimitException(string message) : TransientException(message);

/// <summary>Este modelo não vai responder tão cedo: acabou a quota do dia, ou não existe para esta conta.</summary>
public class ModelUnavailableException(string message) : DomainException(message);

/// <summary>O orçamento não chega. A etapa para e pede decisão.</summary>
public class BudgetExceededException(string message) : DomainException(message);

public class PublishingOptions
{
    /// <summary>"Simulado" não envia nada para fora. "YouTube" publica mesmo.</summary>
    public string Mode { get; set; } = "Simulado";
    public bool IsLive => Mode.Equals("YouTube", StringComparison.OrdinalIgnoreCase);
}
