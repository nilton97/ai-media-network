using System.Text.Json;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.Application.Workflow;

public record StepMessage(Guid StepId);

/// <summary>
/// Máquina de estados do episódio. É determinística: nenhum modelo de IA decide a etapa seguinte.
/// Cada transição grava o resultado e a mensagem seguinte na mesma transação (outbox).
/// </summary>
public class WorkflowEngine(IAppDb db, TimeProvider clock)
{
    public const int MaxAttempts = 5;
    public const int MaxRevisions = 5;

    public static readonly StepType[] Flow =
    [
        StepType.Research, StepType.FactCheck, StepType.EditorialPlan, StepType.Dialogue, StepType.Script,
        StepType.ScriptFactCheck, StepType.ScriptApproval, StepType.Storyboard, StepType.Production,
        StepType.Quality, StepType.VideoApproval, StepType.Publish
    ];

    public static string RoutingKey(StepType type) => $"step.{type.ToString().ToLowerInvariant()}";

    public WorkflowExecution Start(Episode episode)
    {
        var workflow = new WorkflowExecution { EpisodeId = episode.Id };
        db.Workflows.Add(workflow);
        AddStep(workflow.Id, Flow[0], 1, "");
        return workflow;
    }

    /// <summary>Reserva a etapa para um worker. Devolve null se outro já a tiver ou se já terminou.</summary>
    public async Task<StepExecution?> ClaimAsync(Guid stepId, TimeSpan lease, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var token = Guid.NewGuid();
        var rows = await db.Steps
            .Where(s => s.Id == stepId && s.Workflow!.Status == WorkflowStatus.Running &&
                        (s.Status == StepStatus.Pending || (s.Status == StepStatus.Running && s.LeaseUntil < now)))
            .ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Status, StepStatus.Running)
                .SetProperty(s => s.LeaseToken, token)
                .SetProperty(s => s.LeaseUntil, now + lease)
                .SetProperty(s => s.Attempts, s => s.Attempts + 1)
                .SetProperty(s => s.StartedAt, now)
                .SetProperty(s => s.Error, ""), ct);
        return rows == 0 ? null : await db.Steps.AsNoTracking().FirstAsync(s => s.Id == stepId, ct);
    }

    public Task RenewAsync(Guid stepId, Guid token, TimeSpan lease, CancellationToken ct) =>
        Owned(stepId, token).ExecuteUpdateAsync(u => u.SetProperty(s => s.LeaseUntil, clock.GetUtcNow() + lease), ct);

    /// <summary>Conclui a etapa e cria a seguinte. Um resultado repetido ou fora de prazo é ignorado.</summary>
    public async Task<bool> CompleteAsync(Guid stepId, Guid token, object? output, Func<Task>? alsoSave = null, CancellationToken ct = default)
    {
        var done = false;
        await db.InTransactionAsync(async () =>
        {
            var now = clock.GetUtcNow();
            var json = output is null ? "" : JsonSerializer.Serialize(output, Json.Options);
            var rows = await Owned(stepId, token).ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Status, StepStatus.Completed)
                .SetProperty(s => s.Output, json)
                .SetProperty(s => s.FinishedAt, now)
                .SetProperty(s => s.LeaseToken, (Guid?)null)
                .SetProperty(s => s.LeaseUntil, (DateTimeOffset?)null), ct);
            if (rows == 0) return;
            if (alsoSave is not null) await alsoSave();
            await AdvanceAsync(stepId, ct);
            await db.SaveChangesAsync(ct);
            done = true;
        }, ct);
        return done;
    }

    /// <summary>Põe a etapa à espera de uma pessoa.</summary>
    public async Task AwaitApprovalAsync(Guid stepId, Guid token, ApprovalKind kind, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            var rows = await Owned(stepId, token).ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Status, StepStatus.AwaitingApproval)
                .SetProperty(s => s.LeaseToken, (Guid?)null)
                .SetProperty(s => s.LeaseUntil, (DateTimeOffset?)null), ct);
            if (rows == 0) return;
            var step = await db.Steps.Include(s => s.Workflow).FirstAsync(s => s.Id == stepId, ct);
            step.Workflow!.Status = WorkflowStatus.AwaitingApproval;
            db.Approvals.Add(new ApprovalTask { EpisodeId = step.Workflow.EpisodeId, StepId = stepId, Kind = kind });
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    public async Task FailAsync(Guid stepId, Guid token, string error, bool transient, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            var step = await db.Steps.Include(s => s.Workflow).FirstOrDefaultAsync(s => s.Id == stepId, ct);
            if (step is null || step.LeaseToken != token || step.Status != StepStatus.Running) return;
            step.Error = error.Length > 2000 ? error[..2000] : error;
            step.LeaseToken = null;
            step.LeaseUntil = null;
            if (transient && step.Attempts < MaxAttempts)
            {
                step.Status = StepStatus.RetryPending;
                step.NextAttemptAt = clock.GetUtcNow() + Backoff(step.Attempts);
            }
            else
            {
                step.Status = StepStatus.Failed;
                step.FinishedAt = clock.GetUtcNow();
                step.Workflow!.Status = WorkflowStatus.Failed;
            }
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>Volta a uma etapa anterior com um comentário. As etapas já feitas ficam no histórico.</summary>
    public async Task RewindAsync(StepExecution from, StepType target, string feedback, CancellationToken ct)
    {
        var revision = 1 + await db.Steps.Where(s => s.WorkflowId == from.WorkflowId && s.Type == target).MaxAsync(s => s.Revision, ct);
        if (revision > MaxRevisions) throw new DomainException($"A etapa já foi repetida {MaxRevisions} vezes. Cancela o episódio ou corrige o guião à mão.");
        var workflow = await db.Workflows.FirstAsync(w => w.Id == from.WorkflowId, ct);
        workflow.Status = WorkflowStatus.Running;
        AddStep(from.WorkflowId, target, revision, feedback);
    }

    /// <summary>Repete uma etapa falhada, a pedido de uma pessoa.</summary>
    public async Task RetryAsync(Guid stepId, CancellationToken ct)
    {
        var step = await db.Steps.Include(s => s.Workflow).FirstAsync(s => s.Id == stepId, ct);
        if (step.Status != StepStatus.Failed) throw new DomainException("Só é possível repetir etapas que falharam.");
        step.Status = StepStatus.Pending;
        step.Attempts = 0;
        step.Error = "";
        step.Workflow!.Status = WorkflowStatus.Running;
        Enqueue(step);
        await db.SaveChangesAsync(ct);
    }

    public async Task CancelAsync(Guid episodeId, CancellationToken ct)
    {
        var workflow = await db.Workflows.Include(w => w.Steps).Include(w => w.Episode).FirstAsync(w => w.EpisodeId == episodeId, ct);
        if (workflow.Status is WorkflowStatus.Completed or WorkflowStatus.Cancelled) throw new DomainException("O episódio já terminou.");
        workflow.Status = WorkflowStatus.Cancelled;
        workflow.Episode!.Status = EpisodeStatus.Cancelled;
        foreach (var step in workflow.Steps.Where(s => s.Status is not (StepStatus.Completed or StepStatus.Failed or StepStatus.Rejected)))
        {
            step.Status = StepStatus.Cancelled;
            step.LeaseToken = null;
        }
        foreach (var approval in await db.Approvals.Where(a => a.EpisodeId == episodeId && a.Status == ApprovalStatus.Pending).ToListAsync(ct))
        {
            approval.Status = ApprovalStatus.Rejected;
            approval.Comment = "Episódio cancelado";
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Recupera etapas de workers que morreram e lança as repetições cuja hora chegou.</summary>
    public async Task<int> RecoverAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var touched = 0;
        await db.InTransactionAsync(async () =>
        {
            var steps = await db.Steps.Include(s => s.Workflow)
                .Where(s => s.Workflow!.Status == WorkflowStatus.Running &&
                            ((s.Status == StepStatus.Running && s.LeaseUntil < now) ||
                             (s.Status == StepStatus.RetryPending && s.NextAttemptAt <= now)))
                .OrderBy(s => s.CreatedAt).Take(100).ToListAsync(ct);
            foreach (var step in steps)
            {
                if (step.Status == StepStatus.Running && step.Attempts >= MaxAttempts)
                {
                    step.Status = StepStatus.Failed;
                    step.Error = "O worker deixou de responder em todas as tentativas.";
                    step.Workflow!.Status = WorkflowStatus.Failed;
                }
                else
                {
                    step.Status = StepStatus.Pending;
                    Enqueue(step);
                }
                step.LeaseToken = null;
                step.LeaseUntil = null;
                step.NextAttemptAt = null;
            }
            touched = steps.Count;
            await db.SaveChangesAsync(ct);
        }, ct);
        return touched;
    }

    public static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Min(1800, 15 * Math.Pow(3, attempt - 1)));

    public async Task AdvanceAsync(Guid stepId, CancellationToken ct)
    {
        var step = await db.Steps.AsNoTracking().FirstAsync(s => s.Id == stepId, ct);
        var workflow = await db.Workflows.FirstAsync(w => w.Id == step.WorkflowId, ct);
        var index = Array.IndexOf(Flow, step.Type);
        if (index == Flow.Length - 1)
        {
            workflow.Status = WorkflowStatus.Completed;
            return;
        }
        var next = Flow[index + 1];
        var revision = 1 + (await db.Steps.Where(s => s.WorkflowId == step.WorkflowId && s.Type == next).MaxAsync(s => (int?)s.Revision, ct) ?? 0);
        workflow.Status = WorkflowStatus.Running;
        AddStep(step.WorkflowId, next, revision, "");
    }

    private IQueryable<StepExecution> Owned(Guid stepId, Guid token) =>
        db.Steps.Where(s => s.Id == stepId && s.LeaseToken == token && s.Status == StepStatus.Running);

    private void AddStep(Guid workflowId, StepType type, int revision, string feedback)
    {
        var step = new StepExecution { WorkflowId = workflowId, Type = type, Revision = revision, Feedback = feedback };
        db.Steps.Add(step);
        Enqueue(step);
    }

    private void Enqueue(StepExecution step) => db.Outbox.Add(new OutboxMessage
    {
        RoutingKey = RoutingKey(step.Type),
        Payload = JsonSerializer.Serialize(new StepMessage(step.Id), Json.Options)
    });
}
