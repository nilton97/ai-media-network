namespace AIMediaNetwork.Domain;

public enum StepType
{
    Research, FactCheck, EditorialPlan, Dialogue, Script, ScriptFactCheck, ScriptApproval,
    Storyboard, Production, Quality, VideoApproval, Publish
}

public enum StepStatus { Pending, Scheduled, Running, Completed, Failed, RetryPending, Cancelled, AwaitingApproval, Rejected }

public enum WorkflowStatus { Running, AwaitingApproval, Completed, Failed, Cancelled }

public enum EpisodeStatus { InProduction, ReadyToPublish, Scheduled, Published, Rejected, Cancelled, Failed }

public enum TopicStatus { New, Selected, Discarded }

public enum ClaimVerdict { Unverified, Supported, Contradicted, Insufficient }

public enum DebateFormat { Conversation, RoundTable, Debate, IntenseDebate, Interview, JointAnalysis, Comparison, QuestionsAndAnswers, Educational, Humorous }

public enum ApprovalKind { Script, Video }

public enum ApprovalStatus { Pending, Approved, Rejected }

public enum PublishingStatus { Pending, Uploading, Scheduled, Published, Failed, Simulated }

public enum AiProviderKind { Simulated, OpenAI, Gemini, Anthropic, XAI }

public enum VisualKind { Studio, Card, Generative }

public static class Roles
{
    public const string Admin = "Administrador";
    public const string Editor = "Editor";
    public const string Producer = "Produtor";
    public const string Approver = "Aprovador";
    public const string Reader = "Leitor";
    public static readonly string[] All = [Admin, Editor, Producer, Approver, Reader];
}
