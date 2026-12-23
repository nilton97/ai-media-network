using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.Application.Services;

public record BudgetStatus(decimal EpisodeSpent, decimal EpisodeLimit, decimal ChannelSpent, decimal ChannelLimit, decimal NetworkSpent, decimal NetworkLimit);

public class CostService(IAppDb db, TimeProvider clock)
{
    public async Task<BudgetStatus> StatusAsync(Guid episodeId, CancellationToken ct)
    {
        var e = await db.Episodes.AsNoTracking().Where(x => x.Id == episodeId)
            .Select(x => new { x.ChannelId, x.Program!.EpisodeBudget, x.Channel!.MonthlyBudget, x.Channel.NetworkId }).FirstAsync(ct);
        var networkLimit = await db.Networks.Where(n => n.Id == e.NetworkId).Select(n => n.MonthlyBudget).FirstAsync(ct);
        var now = clock.GetUtcNow();
        var month = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var episode = await db.Costs.Where(c => c.EpisodeId == episodeId).SumAsync(c => c.Amount, ct);
        var channel = await db.Costs.Where(c => c.ChannelId == e.ChannelId && c.CreatedAt >= month).SumAsync(c => c.Amount, ct);
        var network = await db.Costs
            .Where(c => c.CreatedAt >= month && db.Channels.Any(x => x.Id == c.ChannelId && x.NetworkId == e.NetworkId)).SumAsync(c => c.Amount, ct);
        return new(episode, e.EpisodeBudget, channel, e.MonthlyBudget, network, networkLimit);
    }

    /// <summary>Verifica o pior caso antes de gastar. Só avança se couber nos três orçamentos.</summary>
    public async Task EnsureAsync(Guid episodeId, decimal worstCase, CancellationToken ct)
    {
        if (worstCase <= 0) return;
        var s = await StatusAsync(episodeId, ct);
        if (s.EpisodeSpent + worstCase > s.EpisodeLimit)
            throw new BudgetExceededException($"O orçamento do episódio não chega: {s.EpisodeSpent:0.00} gastos de {s.EpisodeLimit:0.00}, e esta etapa pode custar {worstCase:0.00}.");
        if (s.ChannelSpent + worstCase > s.ChannelLimit)
            throw new BudgetExceededException($"O orçamento mensal do canal não chega: {s.ChannelSpent:0.00} gastos de {s.ChannelLimit:0.00}.");
        if (s.NetworkSpent + worstCase > s.NetworkLimit)
            throw new BudgetExceededException($"O orçamento mensal da rede não chega: {s.NetworkSpent:0.00} gastos de {s.NetworkLimit:0.00}.");
    }
}
