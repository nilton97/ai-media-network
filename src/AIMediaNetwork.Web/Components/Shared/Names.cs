using AIMediaNetwork.Domain;

namespace AIMediaNetwork.Web.Components.Shared;

/// <summary>Nomes em português do que o código guarda em inglês.</summary>
public static class Names
{
    public static readonly string[] Days = ["Segunda", "Terça", "Quarta", "Quinta", "Sexta", "Sábado", "Domingo"];

    public static string Of(Enum value) => value switch
    {
        StepType.Research => "Investigação", StepType.FactCheck => "Fact-checking", StepType.EditorialPlan => "Planeamento", StepType.Dialogue => "Diálogo",
        StepType.Script => "Guião", StepType.ScriptFactCheck => "Factos do guião", StepType.ScriptApproval => "Aprovação do guião", StepType.Storyboard => "Storyboard",
        StepType.Production => "Produção do vídeo", StepType.Quality => "Controlo de qualidade", StepType.VideoApproval => "Aprovação do vídeo", StepType.Publish => "Publicação",
        StepStatus.Pending => "Em fila", StepStatus.Scheduled => "Agendada", StepStatus.Running => "A correr", StepStatus.Completed => "Concluída", StepStatus.Failed => "Falhou",
        StepStatus.RetryPending => "Vai repetir", StepStatus.Cancelled => "Cancelada", StepStatus.AwaitingApproval => "À espera de ti", StepStatus.Rejected => "Devolvida",
        EpisodeStatus.InProduction => "Em produção", EpisodeStatus.ReadyToPublish => "Pronto", EpisodeStatus.Scheduled => "Agendado", EpisodeStatus.Published => "Publicado",
        EpisodeStatus.Rejected => "Rejeitado", EpisodeStatus.Cancelled => "Cancelado", EpisodeStatus.Failed => "Falhou",
        WorkflowStatus.Running => "A correr", WorkflowStatus.AwaitingApproval => "À espera de aprovação", WorkflowStatus.Completed => "Concluído", WorkflowStatus.Failed => "Parado por erro", WorkflowStatus.Cancelled => "Cancelado",
        TopicStatus.New => "Novo", TopicStatus.Selected => "Em produção", TopicStatus.Discarded => "Descartado",
        ClaimVerdict.Supported => "Confirmada", ClaimVerdict.Contradicted => "Desmentida", ClaimVerdict.Insufficient => "Sem prova suficiente", ClaimVerdict.Unverified => "Por verificar",
        PublishingStatus.Pending => "Pendente", PublishingStatus.Uploading => "A enviar", PublishingStatus.Scheduled => "Agendado", PublishingStatus.Published => "Publicado", PublishingStatus.Failed => "Falhou", PublishingStatus.Simulated => "Simulado, não enviado",
        ApprovalStatus.Pending => "Pendente", ApprovalStatus.Approved => "Aprovado", ApprovalStatus.Rejected => "Devolvido",
        DebateFormat.Conversation => "Conversa", DebateFormat.RoundTable => "Mesa-redonda", DebateFormat.Debate => "Debate", DebateFormat.IntenseDebate => "Debate intenso", DebateFormat.Interview => "Entrevista",
        DebateFormat.JointAnalysis => "Análise conjunta", DebateFormat.Comparison => "Comparação", DebateFormat.QuestionsAndAnswers => "Perguntas e respostas", DebateFormat.Educational => "Explicação educativa", DebateFormat.Humorous => "Conversa humorística",
        AiProviderKind.Simulated => "Simulado", AiProviderKind.XAI => "xAI",
        _ => value.ToString()
    };

    private static readonly System.Globalization.CultureInfo Portuguese = System.Globalization.CultureInfo.GetCultureInfo("pt-PT");

    public static string When(DateTimeOffset? value, string zone = "Europe/Lisbon") =>
        value is null ? "—" : TimeZoneInfo.ConvertTime(value.Value, TimeZoneInfo.FindSystemTimeZoneById(zone)).ToString("d MMM, HH:mm", Portuguese);

    public static string Money(decimal value) => value.ToString("0.00", Portuguese) + " €";
    public static string Number(double value, string format = "N0") => value.ToString(format, Portuguese);
}
