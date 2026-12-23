namespace AIMediaNetwork.Domain;

public class VirtualCharacter : Entity, INetworkScoped
{
    public Guid NetworkId { get; set; }
    public Guid BrandId { get; set; }
    public Brand? Brand { get; set; }
    public required string Name { get; set; }
    public string Role { get; set; } = "";
    public string Personality { get; set; } = "";
    /// <summary>Lugar no estúdio: A à esquerda, B à direita.</summary>
    public string Seat { get; set; } = "A";
    public string Voice { get; set; } = "pf_dora";
    public string VoiceLicense { get; set; } = "";
    public Guid? AiModelId { get; set; }
    public AiModel? AiModel { get; set; }
    public int Version { get; set; } = 1;
}

public class ProgramCharacter
{
    public Guid ProgramId { get; set; }
    public Guid CharacterId { get; set; }
    public VirtualCharacter? Character { get; set; }
}

public class AiModel : Entity
{
    public AiProviderKind Provider { get; set; }
    public required string Name { get; set; }
    /// <summary>Preço por milhão de tokens, na moeda da rede.</summary>
    public decimal InputPricePerMillion { get; set; }
    public decimal OutputPricePerMillion { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public class AgentDefinition : Entity
{
    public required string Key { get; set; }
    public required string Name { get; set; }
    public Guid AiModelId { get; set; }
    public AiModel? AiModel { get; set; }
    public int MaxOutputTokens { get; set; } = 2000;
    public int TimeoutSeconds { get; set; } = 90;
    public bool IsEnabled { get; set; } = true;
    public List<PromptVersion> Prompts { get; set; } = [];
}

public class PromptVersion : Entity
{
    public Guid AgentId { get; set; }
    public int Number { get; set; }
    public required string SystemPrompt { get; set; }
    public bool IsActive { get; set; }
}

public class AgentExecution : Entity
{
    public Guid? EpisodeId { get; set; }
    public required string AgentKey { get; set; }
    public int PromptNumber { get; set; }
    public required string Model { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal Cost { get; set; }
    public int DurationMs { get; set; }
    public bool Succeeded { get; set; }
    public string Output { get; set; } = "";
    public string Error { get; set; } = "";
}

public class CostEntry : Entity
{
    public Guid ChannelId { get; set; }
    public Guid EpisodeId { get; set; }
    public required string Category { get; set; }
    public decimal Amount { get; set; }
    public string Detail { get; set; } = "";
}

public class WorkflowExecution : Entity
{
    public Guid EpisodeId { get; set; }
    public Episode? Episode { get; set; }
    public WorkflowStatus Status { get; set; } = WorkflowStatus.Running;
    public List<StepExecution> Steps { get; set; } = [];
}

public class StepExecution : Entity
{
    public Guid WorkflowId { get; set; }
    public WorkflowExecution? Workflow { get; set; }
    public StepType Type { get; set; }
    /// <summary>Sobe quando uma rejeição obriga a repetir a etapa.</summary>
    public int Revision { get; set; } = 1;
    public StepStatus Status { get; set; } = StepStatus.Pending;
    public int Attempts { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>Comentário de quem pediu a correção.</summary>
    public string Feedback { get; set; } = "";
    public string Output { get; set; } = "";
    public string Error { get; set; } = "";
}

public class ApprovalTask : Entity
{
    public Guid EpisodeId { get; set; }
    public Episode? Episode { get; set; }
    public Guid StepId { get; set; }
    public ApprovalKind Kind { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public string DecidedBy { get; set; } = "";
    public DateTimeOffset? DecidedAt { get; set; }
    public string Comment { get; set; } = "";
}

public class WorkerDefinition : Entity
{
    public required string Key { get; set; }
    public required string Name { get; set; }
    /// <summary>Vazio quando o worker reage a eventos.</summary>
    public string Cron { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public int MaxConcurrency { get; set; } = 1;
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? NextRunAt { get; set; }
    public string LastResult { get; set; } = "";
    public bool RunRequested { get; set; }
}

public class OutboxMessage : Entity
{
    public required string RoutingKey { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}
