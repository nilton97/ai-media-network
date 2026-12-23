using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.Workers;

/// <summary>
/// Lança os trabalhos com hora marcada. A reserva é um UPDATE condicional na base de dados,
/// por isso várias instâncias podem correr sem executar o mesmo trabalho duas vezes.
/// </summary>
public class SchedulerLoop(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SchedulerLoop> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var running = new Dictionary<string, Task>();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                var zone = await db.Networks.Select(n => n.TimeZone).FirstOrDefaultAsync(ct) ?? "Europe/Lisbon";
                foreach (var worker in await db.Workers.AsNoTracking().Where(w => w.Cron != "").ToListAsync(ct))
                {
                    if (running.TryGetValue(worker.Key, out var task) && !task.IsCompleted) continue;
                    var now = clock.GetUtcNow();
                    var next = SchedulingService.NextRun(worker.Cron, zone, now);
                    if (worker.NextRunAt is null && !worker.RunRequested)
                    {
                        await db.Workers.Where(w => w.Id == worker.Id && w.NextRunAt == null).ExecuteUpdateAsync(u => u.SetProperty(w => w.NextRunAt, next), ct);
                        continue;
                    }
                    var claimed = await db.Workers.Where(w => w.Id == worker.Id && (w.RunRequested || (w.IsEnabled && w.NextRunAt <= now)))
                        .ExecuteUpdateAsync(u => u.SetProperty(w => w.NextRunAt, next).SetProperty(w => w.LastRunAt, now).SetProperty(w => w.RunRequested, false), ct);
                    if (claimed == 1) running[worker.Key] = ExecuteWorkerAsync(worker.Key, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Falha no agendador"); }
            await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        await Task.WhenAll(running.Values).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task ExecuteWorkerAsync(string key, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDb>();
        string result;
        try
        {
            result = key switch
            {
                "trends" => await TrendsAsync(services, db, ct),
                "planner" => $"{await services.GetRequiredService<SlotPlanner>().PlanAsync(ct)} episódios criados",
                "analytics" => $"{await services.GetRequiredService<AnalyticsService>().CollectAsync(ct)} métricas recolhidas",
                "recovery" => $"{await services.GetRequiredService<WorkflowEngine>().RecoverAsync(ct)} etapas retomadas",
                _ => "sem executor"
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            logger.LogError(ex, "O worker {Worker} falhou", key);
            result = "Falhou: " + ex.Message;
        }
        if (result.Length > 500) result = result[..500];
        await db.Workers.Where(w => w.Key == key).ExecuteUpdateAsync(u => u.SetProperty(w => w.LastResult, result), CancellationToken.None);
    }

    private static async Task<string> TrendsAsync(IServiceProvider services, AppDb db, CancellationToken ct)
    {
        var trends = services.GetRequiredService<TrendService>();
        var niches = (await db.Niches.AsNoTracking().ToListAsync(ct)).Where(n => n.FeedUrls.Count > 0).ToList();
        var total = 0;
        foreach (var niche in niches) total += await trends.DiscoverAsync(niche.Id, ct);
        return $"{total} temas novos em {niches.Count} nichos com fontes";
    }
}
