using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using Cronos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AIMediaNetwork.Application.Services;

public class SchedulingService(IAppDb db)
{
    public static readonly TimeSpan PlanningWindow = TimeSpan.FromHours(72);
    public const double MinimumScore = 0.35;

    public static DateTimeOffset? NextRun(string cron, string timeZone, DateTimeOffset after) =>
        cron == "" ? null : CronExpression.Parse(cron).GetNextOccurrence(after, TimeZoneInfo.FindSystemTimeZoneById(timeZone));

    public async Task<ProgramSlot> AddSlotAsync(Guid channelId, Guid programId, int day, TimeOnly time, int duration, CancellationToken ct)
    {
        if (!await db.ChannelPrograms.AnyAsync(x => x.ChannelId == channelId && x.ProgramId == programId, ct))
            throw new DomainException("Este programa não pertence ao canal.");
        var slot = ProgramSlot.Create(channelId, programId, day, time, duration);
        var clash = await db.Slots.Include(s => s.Program).FirstOrDefaultAsync(s => s.ChannelId == channelId && s.IsActive && s.StartMinute < slot.StartMinute + slot.DurationMinutes && s.StartMinute + s.DurationMinutes > slot.StartMinute, ct);
        if (clash is not null) throw new DomainException($"Conflito com '{clash.Program!.Name}', das {clash.LocalTime:HH:mm} às {clash.LocalTime.AddMinutes(clash.DurationMinutes):HH:mm}.");
        db.Slots.Add(slot);
        await db.SaveChangesAsync(ct);
        return slot;
    }

    public async Task<DateTimeOffset?> NextFreeSlotAsync(Episode episode, DateTimeOffset after, CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await db.Channels.Where(c => c.Id == episode.ChannelId)
            .Join(db.Networks, c => c.NetworkId, n => n.Id, (_, n) => n.TimeZone).FirstAsync(ct));
        var slots = await db.Slots.AsNoTracking().Where(s => s.ChannelId == episode.ChannelId && s.ProgramId == episode.ProgramId && s.IsActive).ToListAsync(ct);
        if (slots.Count == 0) return null;
        var taken = (await db.Episodes.Where(e => e.ChannelId == episode.ChannelId && e.PublishAt > after && e.Id != episode.Id && e.Status != EpisodeStatus.Cancelled).Select(e => e.PublishAt!.Value).ToListAsync(ct)).ToHashSet();
        for (var (i, from) = (0, after); i < 60; i++)
        {
            var next = slots.Min(s => s.NextOccurrence(from, zone));
            if (!taken.Contains(next)) return next;
            from = next;
        }
        return null;
    }
}

public class EpisodeService(IAppDb db, WorkflowEngine engine)
{
    public async Task<Episode> CreateAsync(Guid topicId, Guid channelId, Guid programId, DateTimeOffset? publishAt, CancellationToken ct, bool automatic = false, string authorNote = "")
    {
        var topic = await db.Topics.FirstAsync(t => t.Id == topicId, ct);
        var channel = await db.Channels.Include(c => c.Niche).FirstAsync(c => c.Id == channelId, ct);
        if (topic.NicheId != channel.NicheId) throw new DomainException("O tema é de outro nicho.");
        if (topic.Status != TopicStatus.New) throw new DomainException("Este tema já foi usado ou descartado.");
        if (!await db.ChannelPrograms.AnyAsync(x => x.ChannelId == channelId && x.ProgramId == programId, ct)) throw new DomainException("O programa não pertence a este canal.");
        var forbidden = channel.Niche!.ForbiddenTopics.FirstOrDefault(f => TextTools.Normalize(topic.Title).Contains(TextTools.Normalize(f)));
        if (forbidden is not null) throw new DomainException($"O tema toca em '{forbidden}', que está proibido neste nicho.");
        var episode = new Episode { ChannelId = channelId, ProgramId = programId, TopicId = topicId, Title = topic.Title, PublishAt = publishAt?.ToUniversalTime(), IsAutomatic = automatic, AuthorNote = authorNote.Trim() };
        topic.Status = TopicStatus.Selected;
        db.Episodes.Add(episode);
        engine.Start(episode);
        await db.SaveChangesAsync(ct);
        return episode;
    }

    /// <summary>Guarda uma edição humana como nova versão. As anteriores não mudam.</summary>
    public async Task<ScriptVersion> SaveScriptAsync(Guid episodeId, string title, string description, IReadOnlyList<string> texts, string user, CancellationToken ct)
    {
        if (!await db.Approvals.AnyAsync(a => a.EpisodeId == episodeId && a.Kind == ApprovalKind.Script && a.Status == ApprovalStatus.Pending, ct))
            throw new DomainException("O guião só pode ser editado enquanto espera aprovação.");
        var current = await db.Scripts.AsNoTracking().Where(s => s.EpisodeId == episodeId).OrderByDescending(s => s.Number).FirstAsync(ct);
        if (texts.Count != current.Lines.Count) throw new DomainException("O número de falas mudou entretanto. Recarrega a página.");
        if (texts.Any(string.IsNullOrWhiteSpace)) throw new DomainException("Nenhuma fala pode ficar vazia.");
        var version = new ScriptVersion
        {
            EpisodeId = episodeId, Number = current.Number + 1, Title = title.Trim(), Description = description.Trim(), Tags = current.Tags,
            Lines = current.Lines.Select((l, i) => l with { Text = texts[i].Trim() }).ToList(), Translations = current.Translations, CreatedBy = user
        };
        db.Scripts.Add(version);
        await db.SaveChangesAsync(ct);
        return version;
    }
}

public class ApprovalService(IAppDb db, WorkflowEngine engine, TimeProvider clock)
{
    public const int MinimumAuthorNote = 80;

    public async Task ApproveScriptAsync(Guid approvalId, string authorNote, string user, CancellationToken ct)
    {
        authorNote = authorNote.Trim();
        if (authorNote.Length < MinimumAuthorNote)
            throw new DomainException($"Escreve a tua perspetiva com pelo menos {MinimumAuthorNote} caracteres. O YouTube recusa conteúdo de IA sem um ponto de vista próprio.");
        await DecideAsync(approvalId, ApprovalKind.Script, true, user, "", async a =>
        {
            var script = await db.Scripts.Where(s => s.EpisodeId == a.EpisodeId).OrderByDescending(s => s.Number).FirstAsync(ct);
            await db.Scripts.Where(s => s.EpisodeId == a.EpisodeId && s.IsApproved).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsApproved, false), ct);
            script.IsApproved = true;
            a.Episode!.AuthorNote = authorNote;
        }, null, ct);
    }

    public Task ApproveVideoAsync(Guid approvalId, bool syntheticMedia, bool madeForKids, string user, CancellationToken ct) =>
        DecideAsync(approvalId, ApprovalKind.Video, true, user, "", async a =>
        {
            var isKids = await db.Channels.Where(c => c.Id == a.Episode!.ChannelId).Select(c => c.Niche!.IsForKids).FirstAsync(ct);
            if (isKids && !madeForKids) throw new DomainException("Este canal é infantil: o vídeo tem de ser marcado como feito para crianças.");
            a.Episode!.ContainsSyntheticMedia = syntheticMedia;
            a.Episode.MadeForKids = madeForKids;
            a.Episode.Status = EpisodeStatus.ReadyToPublish;
        }, null, ct);

    public Task RejectAsync(Guid approvalId, StepType target, string comment, string user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(comment)) throw new DomainException("Explica o que tem de mudar.");
        if (target is not (StepType.Dialogue or StepType.Script or StepType.Production)) throw new DomainException("Só é possível voltar ao diálogo, ao guião ou à produção.");
        return DecideAsync(approvalId, null, false, user, comment.Trim(), _ => Task.CompletedTask, target, ct);
    }

    private async Task DecideAsync(Guid approvalId, ApprovalKind? kind, bool approve, string user, string comment, Func<ApprovalTask, Task> apply, StepType? target, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            var approval = await db.Approvals.Include(a => a.Episode).FirstAsync(a => a.Id == approvalId, ct);
            if (kind is not null && approval.Kind != kind) throw new DomainException("Esta aprovação é de outro tipo.");
            if (approval.Kind == ApprovalKind.Script && target == StepType.Production) throw new DomainException("O vídeo ainda não foi produzido.");
            var now = clock.GetUtcNow();
            // Duas pessoas a decidir ao mesmo tempo: só a primeira conta.
            var rows = await db.Steps.Where(s => s.Id == approval.StepId && s.Status == StepStatus.AwaitingApproval).ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Status, approve ? StepStatus.Completed : StepStatus.Rejected).SetProperty(s => s.FinishedAt, now).SetProperty(s => s.Feedback, comment), ct);
            if (rows == 0) throw new DomainException("Esta aprovação já foi decidida.");
            approval.Status = approve ? ApprovalStatus.Approved : ApprovalStatus.Rejected;
            approval.DecidedBy = user;
            approval.DecidedAt = now;
            approval.Comment = comment;
            await apply(approval);
            db.AuditLogs.Add(new AuditLog { UserName = user, Action = approve ? "Aprovou" : "Pediu correção", Target = $"{(approval.Kind == ApprovalKind.Script ? "Guião" : "Vídeo")}: {approval.Episode!.Title}", Detail = comment });
            if (approve) await engine.AdvanceAsync(approval.StepId, ct);
            else
            {
                var step = await db.Steps.AsNoTracking().FirstAsync(s => s.Id == approval.StepId, ct);
                await engine.RewindAsync(step, target!.Value, comment, ct);
            }
            await db.SaveChangesAsync(ct);
        }, ct);
    }
}

/// <summary>Recebe a resposta do serviço Python e fecha a etapa de produção.</summary>
public class RenderResultService(IAppDb db, WorkflowEngine engine)
{
    public async Task HandleAsync(RenderResult result, CancellationToken ct)
    {
        if (!result.Succeeded)
        {
            await engine.FailAsync(result.StepId, result.LeaseToken, result.Error, transient: true, ct);
            return;
        }
        var info = await db.Steps.Where(s => s.Id == result.StepId).Select(s => new { s.Workflow!.EpisodeId }).FirstOrDefaultAsync(ct);
        if (info is null) return;
        await engine.CompleteAsync(result.StepId, result.LeaseToken, new { result.Probe, result.RenderSeconds, result.Warnings }, () =>
        {
            foreach (var f in result.Files ?? [])
                db.Assets.Add(new MediaAsset { EpisodeId = info.EpisodeId, Kind = f.Kind, StoragePath = f.Path, MimeType = f.MimeType, Origin = f.Origin, License = f.License, Probe = f.Kind == "video" ? result.Probe : null });
            return Task.CompletedTask;
        }, ct);
    }
}

public class TrendService(IAppDb db, IFeedReader feeds, TimeProvider clock, ILogger<TrendService> logger)
{
    public async Task<int> DiscoverAsync(Guid nicheId, CancellationToken ct)
    {
        var niche = await db.Niches.AsNoTracking().FirstAsync(n => n.Id == nicheId, ct);
        var items = new List<FeedItem>();
        foreach (var url in niche.FeedUrls)
        {
            try { items.AddRange(await feeds.ReadAsync(url, ct)); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogWarning("A fonte {Url} falhou: {Reason}", url, ex.Message); }
        }
        var now = clock.GetUtcNow();
        var recent = await db.Topics.Where(t => t.NicheId == nicheId && t.CreatedAt > now.AddDays(-60)).Select(t => new { t.Title, t.Fingerprint }).ToListAsync(ct);
        var added = 0;
        foreach (var topic in Rank(niche, items, now))
        {
            if (recent.Any(r => r.Fingerprint == topic.Fingerprint || TextTools.TermSimilarity(r.Title, topic.Title) > 0.6)) continue;
            db.Topics.Add(topic);
            if (++added == 15) break;
        }
        await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>Junta notícias sobre o mesmo assunto e pontua. Só usa o que veio das fontes; nada é inventado.</summary>
    public static List<Topic> Rank(Niche niche, IReadOnlyList<FeedItem> items, DateTimeOffset now)
    {
        var groups = new List<List<FeedItem>>();
        foreach (var item in items.Where(i => i.Title != "" && (i.PublishedAt is null || i.PublishedAt > now.AddDays(-7))))
        {
            var group = groups.FirstOrDefault(g => TextTools.TermSimilarity(g[0].Title, item.Title) > 0.35);
            if (group is null) groups.Add([item]); else group.Add(item);
        }
        var keywords = niche.Keywords.Select(TextTools.Normalize).ToList();
        var forbidden = niche.ForbiddenTopics.Select(TextTools.Normalize).ToList();
        var topics = new List<Topic>();
        foreach (var g in groups)
        {
            var first = g.OrderBy(i => i.PublishedAt ?? now).First();
            var text = TextTools.Normalize(string.Join(' ', g.Select(i => i.Title + " " + i.Summary)));
            if (forbidden.Any(text.Contains)) continue;
            var hits = keywords.Count(k => $" {text} ".Contains($" {k}"));
            var relevance = keywords.Count == 0 ? 0.5 : Math.Min(1, hits / 3.0);
            var newest = g.Max(i => i.PublishedAt);
            var freshness = newest is null ? 0.3 : Math.Exp(-Math.Max(0, (now - newest.Value).TotalHours) / 48);
            var sites = g.Select(i => Uri.TryCreate(i.Url, UriKind.Absolute, out var u) ? u.Host : i.Url).Distinct().Count();
            var confidence = Math.Min(1, sites / 3.0);
            topics.Add(new Topic
            {
                NicheId = niche.Id, Title = first.Title.Length > 300 ? first.Title[..300] : first.Title, Summary = first.Summary.Length > 1000 ? first.Summary[..1000] : first.Summary,
                Sources = g.Select(i => new TopicSource(i.Url, i.Title, i.PublishedAt)).DistinctBy(s => s.Url).ToList(),
                Relevance = relevance, Freshness = freshness, Confidence = confidence,
                Score = Math.Round(0.45 * relevance + 0.3 * freshness + 0.25 * confidence, 3), Fingerprint = TextTools.Fingerprint(first.Title)
            });
        }
        return topics.Where(t => t.Relevance > 0).OrderByDescending(t => t.Score).ToList();
    }
}

/// <summary>Preenche a grelha: para cada espaço próximo sem episódio, escolhe o melhor tema do nicho.</summary>
public class SlotPlanner(IAppDb db, EpisodeService episodes, TimeProvider clock, ILogger<SlotPlanner> logger)
{
    public async Task<int> PlanAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var created = 0;
        var slots = await db.Slots.AsNoTracking().Include(s => s.Channel).Where(s => s.IsActive && s.Channel!.IsActive).ToListAsync(ct);
        var zones = await db.Networks.ToDictionaryAsync(n => n.Id, n => TimeZoneInfo.FindSystemTimeZoneById(n.TimeZone), ct);
        foreach (var (slot, at) in slots.Select(s => (s, s.NextOccurrence(now.AddHours(6), zones[s.Channel!.NetworkId]))).Where(x => x.Item2 < now + SchedulingService.PlanningWindow).OrderBy(x => x.Item2))
        {
            if (await db.Episodes.AnyAsync(e => e.ChannelId == slot.ChannelId && e.PublishAt == at && e.Status != EpisodeStatus.Cancelled, ct)) continue;
            // Um tema só sai num canal da rede, mesmo que os nichos se toquem.
            var used = await db.Episodes.Where(e => e.CreatedAt > now.AddDays(-30)).Select(e => e.Title).ToListAsync(ct);
            var candidates = await db.Topics.AsNoTracking().Where(t => t.NicheId == slot.Channel!.NicheId && t.Status == TopicStatus.New && t.Score >= SchedulingService.MinimumScore)
                .OrderByDescending(t => t.Score).Take(20).ToListAsync(ct);
            var topic = candidates.FirstOrDefault(t => used.All(u => TextTools.TermSimilarity(u, t.Title) < 0.5));
            if (topic is null) { logger.LogInformation("Sem tema com pontuação suficiente para {Channel}", slot.Channel!.Name); continue; }
            await episodes.CreateAsync(topic.Id, slot.ChannelId, slot.ProgramId, at, ct);
            created++;
        }
        return created;
    }
}

public class AnalyticsService(IAppDb db, IVideoPublisher publisher, PublishingOptions options, TimeProvider clock)
{
    public async Task<int> CollectAsync(CancellationToken ct)
    {
        if (!options.IsLive) return 0;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var jobs = await db.PublishingJobs.Where(j => j.ExternalId != "" && j.PlatformAccountId != null).ToListAsync(ct);
        var count = 0;
        foreach (var job in jobs)
        {
            if (job.Status == PublishingStatus.Scheduled && job.PublishAt < clock.GetUtcNow())
            {
                job.Status = PublishingStatus.Published;
                await db.Episodes.Where(e => e.Id == job.EpisodeId).ExecuteUpdateAsync(u => u.SetProperty(e => e.Status, EpisodeStatus.Published), ct);
            }
            var account = await db.PlatformAccounts.FirstAsync(a => a.Id == job.PlatformAccountId, ct);
            foreach (var m in await publisher.ReadMetricsAsync(account, job.ExternalId, today.AddDays(-7), today, ct))
            {
                var row = await db.Metrics.FirstOrDefaultAsync(x => x.PublishingJobId == job.Id && x.Day == m.Day, ct);
                if (row is null) db.Metrics.Add(row = new VideoMetric { PublishingJobId = job.Id, Day = m.Day });
                (row.Views, row.MinutesWatched, row.AverageViewPercentage, row.SubscribersGained) = (m.Views, m.MinutesWatched, m.AverageViewPercentage, m.SubscribersGained);
                count++;
            }
            await db.SaveChangesAsync(ct);
        }
        return count;
    }
}

/// <summary>Temas escolhidos por uma pessoa, com as fontes que ela indicou.</summary>
public class TopicService(IAppDb db)
{
    public async Task<Topic> CreateAsync(Guid nicheId, string title, string summary, IReadOnlyList<string> sourceUrls, CancellationToken ct)
    {
        title = title.Trim();
        if (title.Length is < 8 or > 300) throw new DomainException("O título tem de ter entre 8 e 300 caracteres.");
        var urls = sourceUrls.Select(u => u.Trim()).Where(u => u != "").Distinct().ToList();
        if (urls.Count == 0) throw new DomainException("Indica pelo menos uma fonte. Sem fontes não há nada para verificar.");
        if (urls.Any(u => !Uri.TryCreate(u, UriKind.Absolute, out var x) || x.Scheme != Uri.UriSchemeHttps)) throw new DomainException("As fontes têm de ser endereços HTTPS.");
        if (!await db.Niches.AnyAsync(n => n.Id == nicheId, ct)) throw new DomainException("O nicho não existe.");
        var fingerprint = TextTools.Fingerprint(title);
        if (await db.Topics.AnyAsync(t => t.NicheId == nicheId && t.Fingerprint == fingerprint, ct)) throw new DomainException("Já existe um tema igual neste nicho.");
        var topic = new Topic
        {
            NicheId = nicheId, Title = title, Summary = summary.Trim(), Fingerprint = fingerprint, Relevance = 1, Freshness = 1,
            Confidence = Math.Min(1, urls.Select(u => new Uri(u).Host).Distinct().Count() / 3.0), Score = 0.9, Sources = urls.Select(u => new TopicSource(u, title, null)).ToList()
        };
        db.Topics.Add(topic);
        await db.SaveChangesAsync(ct);
        return topic;
    }
}
