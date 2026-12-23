using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AIMediaNetwork.Application.Workflow;

/// <summary>Executa uma etapa: reserva, corre o handler e grava o desfecho. É igual para todos os workers.</summary>
public class StepProcessor(IAppDb db, WorkflowEngine engine, IEnumerable<IStepHandler> handlers, ILogger<StepProcessor> logger)
{
    public async Task<bool> ProcessAsync(Guid stepId, CancellationToken ct)
    {
        var info = await db.Steps.AsNoTracking().Where(s => s.Id == stepId).Select(s => new { s.Type, s.Workflow!.EpisodeId }).FirstOrDefaultAsync(ct);
        if (info is null) return false;
        var handler = handlers.First(h => h.Type == info.Type);
        var step = await engine.ClaimAsync(stepId, handler.Lease, ct);
        if (step is null) return false;
        var token = step.LeaseToken!.Value;
        var episode = await db.Episodes.AsNoTracking().FirstAsync(e => e.Id == info.EpisodeId, ct);
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["EpisodeId"] = episode.Id, ["ChannelId"] = episode.ChannelId, ["Step"] = info.Type });
        try
        {
            switch (await handler.RunAsync(step, episode, ct))
            {
                case StepOutcome.Done done:
                    await engine.CompleteAsync(stepId, token, done.Output, ct: ct);
                    break;
                case StepOutcome.NeedsApproval approval:
                    await engine.AwaitApprovalAsync(stepId, token, approval.Kind, ct);
                    break;
                case StepOutcome.Rewind rewind:
                    await RewindAsync(step, token, rewind, ct);
                    break;
            }
            logger.LogInformation("Etapa {Step} processada", info.Type);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var transient = ex is TransientException or HttpRequestException or TimeoutException or OperationCanceledException or System.Data.Common.DbException;
            if (ex is not (DomainException or TransientException)) logger.LogError(ex, "Falha inesperada na etapa {Step}", info.Type);
            else logger.LogWarning("Etapa {Step} falhou: {Reason}", info.Type, ex.Message);
            await engine.FailAsync(stepId, token, ex.Message, transient, CancellationToken.None);
        }
        return true;
    }

    private Task RewindAsync(StepExecution step, Guid token, StepOutcome.Rewind rewind, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        var json = System.Text.Json.JsonSerializer.Serialize(rewind.Output, Json.Options);
        var rows = await db.Steps.Where(s => s.Id == step.Id && s.LeaseToken == token && s.Status == StepStatus.Running).ExecuteUpdateAsync(u => u
            .SetProperty(s => s.Status, StepStatus.Rejected).SetProperty(s => s.Output, json).SetProperty(s => s.LeaseToken, (Guid?)null)
            .SetProperty(s => s.LeaseUntil, (DateTimeOffset?)null), ct);
        if (rows == 0) return;
        await engine.RewindAsync(step, rewind.Target, rewind.Feedback, ct);
        await db.SaveChangesAsync(ct);
    }, ct);
}
