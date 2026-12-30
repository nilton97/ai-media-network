using System.Text.RegularExpressions;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.Application.Services;

/// <summary>Um clique, um vídeo: procura as notícias do nicho, escolhe a melhor e põe o episódio a andar.</summary>
public partial class QuickVideoService(IAppDb db, TrendService trends, EpisodeService episodes, IPageReader pages, TimeProvider clock)
{
    /// <summary>Abaixo disto a página é um resumo, um vídeo ou está atrás de uma assinatura.</summary>
    public const int MinimumText = 800;
    public const int MaxTries = 6;

    public async Task<Episode> CreateAsync(Guid channelId, string authorNote, CancellationToken ct)
    {
        var channel = await db.Channels.AsNoTracking().Include(c => c.Niche).Include(c => c.Programs).FirstAsync(c => c.Id == channelId, ct);
        if (channel.Programs.Count == 0) throw new DomainException($"O canal '{channel.Name}' ainda não tem programa.");
        if (channel.Niche!.FeedUrls.Count == 0) throw new DomainException($"O nicho '{channel.Niche.Name}' ainda não tem fontes. Junta uma em Avançado, Nichos.");
        await trends.DiscoverAsync(channel.NicheId, ct);

        var now = clock.GetUtcNow();
        var used = await db.Topics.Where(t => t.Status == TopicStatus.Selected && t.CreatedAt > now.AddDays(-30)).Select(t => t.Title).ToListAsync(ct);
        var candidates = await db.Topics.AsNoTracking().Where(t => t.NicheId == channel.NicheId && t.Status == TopicStatus.New && t.CreatedAt > now.AddDays(-7))
            .OrderByDescending(t => t.Score).ThenByDescending(t => t.CreatedAt).Take(40).ToListAsync(ct);
        foreach (var topic in candidates.Where(t => !IsWeak(t.Title) && used.All(u => TextTools.TermSimilarity(u, t.Title) < 0.5)).Take(MaxTries))
            if (await IsReadableAsync(topic, ct))
                return await episodes.CreateAsync(topic.Id, channelId, channel.Programs[0].ProgramId, null, ct, automatic: true, authorNote: authorNote);
        throw new DomainException("Não encontrei nenhuma tendência nova com um artigo que se consiga ler. Tenta mais tarde ou escolhe outro canal.");
    }

    private async Task<bool> IsReadableAsync(Topic topic, CancellationToken ct)
    {
        foreach (var source in topic.Sources.Take(2))
        {
            try { if ((await pages.ReadTextAsync(source.Url, ct)).Length >= MinimumText) return true; }
            catch (Exception) when (!ct.IsCancellationRequested) { /* Esta fonte não deixa ler o artigo; passa à seguinte. */ }
        }
        return false;
    }

    /// <summary>Listas, promoções e convites não dão um guião com história.</summary>
    public static bool IsWeak(string title) => Weak().IsMatch(title);

    [GeneratedRegex(@"^\s*(the\s+|os\s+|as\s+)?(top\s+)?\d+\s+(best|most|top|ways|things|melhores|formas)|\btop\s+\d+\b|call for|webinar|sponsored|patrocinad|coupon|deals?\b|giveaway|podcast|newsletter|video friday|best of 20", RegexOptions.IgnoreCase)]
    private static partial Regex Weak();
}
