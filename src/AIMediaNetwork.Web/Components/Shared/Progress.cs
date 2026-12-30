using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;

namespace AIMediaNetwork.Web.Components.Shared;

/// <summary>Traduz as doze etapas numa frase que se percebe sem conhecer o sistema.</summary>
public record Progress(string Text, int Percent, string Tone, bool Working)
{
    public static Progress Of(Episode episode, StepExecution? step)
    {
        switch (episode.Status)
        {
            case EpisodeStatus.Published: return new("Publicado", 100, "good", false);
            case EpisodeStatus.Scheduled: return new("Agendado no YouTube", 100, "good", false);
            case EpisodeStatus.Cancelled: return new("Cancelado", 0, "", false);
        }
        if (step is null) return new("Na fila", 0, "", true);
        var percent = 100 * Array.IndexOf(WorkflowEngine.Flow, step.Type) / WorkflowEngine.Flow.Length;
        if (step.Status == StepStatus.Failed) return new("Parou com um erro", percent, "bad", false);
        if (step.Status == StepStatus.AwaitingApproval) return new(step.Type == StepType.VideoApproval ? "Pronto para veres" : "Guião à tua espera", percent, "warn", false);
        if (step is { Type: StepType.Publish, Status: StepStatus.Completed }) return new(episode.UsedSimulation ? "Vídeo de teste aprovado" : "Aprovado, falta pôr no YouTube", 100, "good", false);
        var text = step.Type switch
        {
            StepType.Research or StepType.FactCheck => "A pesquisar e a confirmar factos",
            StepType.EditorialPlan or StepType.Dialogue or StepType.Script or StepType.ScriptFactCheck or StepType.ScriptApproval => "A escrever o guião",
            StepType.Storyboard or StepType.Production or StepType.Quality or StepType.VideoApproval => "A fazer o vídeo",
            _ => "A publicar"
        };
        return new(step.Status == StepStatus.RetryPending ? text + " (nova tentativa em breve)" : text, percent, "", true);
    }
}
