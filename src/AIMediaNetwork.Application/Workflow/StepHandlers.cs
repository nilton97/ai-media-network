using System.Text.RegularExpressions;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Application.Agents;
using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.Application.Workflow;

public abstract record StepOutcome
{
    public record Done(object? Output) : StepOutcome;
    public record NeedsApproval(ApprovalKind Kind) : StepOutcome;
    /// <summary>O trabalho segue noutro serviço, que responde por mensagem.</summary>
    public record Delegated : StepOutcome;
    public record Rewind(StepType Target, string Feedback, object? Output) : StepOutcome;
}

public interface IStepHandler
{
    StepType Type { get; }
    TimeSpan Lease => TimeSpan.FromMinutes(40);
    Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct);
}

public class ResearchStep(IAppDb db, AgentRunner agents, IPageReader pages) : IStepHandler
{
    public StepType Type => StepType.Research;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var topic = await db.Topics.AsNoTracking().FirstAsync(t => t.Id == episode.TopicId, ct);
        var documents = new List<object>();
        var failures = new List<string>();
        foreach (var source in topic.Sources.Take(6))
        {
            try
            {
                var text = await pages.ReadTextAsync(source.Url, ct);
                documents.Add(new { source.Url, source.Title, Text = text.Length > 6000 ? text[..6000] : text });
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                failures.Add($"{source.Url}: {ex.Message}");
            }
        }
        if (documents.Count == 0 && topic.Sources.Count > 0)
            throw new TransientException("Nenhuma das fontes respondeu. " + string.Join(" | ", failures));

        var result = await agents.RunAsync<ResearchOutput>(AgentKeys.Research, episode, new { topic.Title, topic.Summary, Documents = documents }, ct: ct);
        // O modelo pode tirar a barra final ou mudar maiúsculas; o endereço guardado é sempre o da fonte.
        static string Key(string url) => url.Trim().TrimEnd('/').ToLowerInvariant();
        var allowed = topic.Sources.GroupBy(s => Key(s.Url)).ToDictionary(g => g.Key, g => g.First().Url);
        await db.Claims.Where(c => c.EpisodeId == episode.Id).ExecuteDeleteAsync(ct);
        var count = 0;
        foreach (var claim in result.Claims.Take(20))
        {
            // Um URL que não veio das fontes recolhidas é inventado e não conta como prova.
            var evidence = (claim.Evidence ?? []).Where(e => e?.Url is not null && allowed.ContainsKey(Key(e.Url))).Select(e => new Evidence(allowed[Key(e.Url)], e.Excerpt ?? "")).ToList();
            db.Claims.Add(new Claim { EpisodeId = episode.Id, Text = claim.Text, IsAboutPerson = claim.IsAboutPerson, Evidence = evidence });
            count++;
        }
        if (count == 0) throw new DomainException("A investigação não encontrou afirmações que se possam verificar.");
        await db.SaveChangesAsync(ct);
        return new StepOutcome.Done(new { Claims = count, Documents = documents.Count, Failures = failures });
    }
}

public class FactCheckStep(IAppDb db, AgentRunner agents) : IStepHandler
{
    public StepType Type => StepType.FactCheck;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var claims = await db.Claims.Where(c => c.EpisodeId == episode.Id).OrderBy(c => c.Id).ToListAsync(ct);
        var niche = await db.Channels.Where(c => c.Id == episode.ChannelId).Select(c => c.Niche!).AsNoTracking().FirstAsync(ct);
        var result = await agents.RunAsync<FactCheckOutput>(AgentKeys.FactChecker, episode,
            new { Claims = claims.Select((c, i) => new { Index = i, c.Text, c.Evidence }) }, ct: ct);

        for (var i = 0; i < claims.Count; i++)
        {
            var verdict = result.Verdicts.FirstOrDefault(v => v.Index == i);
            (claims[i].Verdict, claims[i].Reason) = Judge(claims[i], verdict, niche.RequiresTwoSources);
        }
        await db.SaveChangesAsync(ct);
        var supported = claims.Count(c => c.Verdict == ClaimVerdict.Supported);
        if (supported == 0) throw new DomainException("Nenhuma afirmação ficou confirmada. O tema não tem base para um episódio.");
        return new StepOutcome.Done(new { Supported = supported, Rejected = claims.Count - supported });
    }

    /// <summary>O modelo opina; estas regras decidem. Sem prova, ou sem duas fontes quando exigidas, não passa.</summary>
    public static (ClaimVerdict, string) Judge(Claim claim, FactVerdict? verdict, bool twoSourcesForPeople)
    {
        if (claim.Evidence.Count == 0) return (ClaimVerdict.Insufficient, "Sem fonte recolhida que a sustente.");
        if (verdict is null) return (ClaimVerdict.Unverified, "O verificador não se pronunciou.");
        if (!Enum.TryParse<ClaimVerdict>(verdict.Verdict, true, out var value)) value = ClaimVerdict.Unverified;
        if (value == ClaimVerdict.Supported && claim.IsAboutPerson && twoSourcesForPeople)
        {
            var domains = claim.Evidence.Select(e => Uri.TryCreate(e.Url, UriKind.Absolute, out var u) ? Site(u.Host) : "").Where(d => d != "").Distinct().Count();
            if (domains < 2) return (ClaimVerdict.Insufficient, "Afirmação sobre uma pessoa com menos de duas fontes independentes.");
        }
        return (value, verdict.Reason ?? "");
    }

    private static string Site(string host)
    {
        var parts = host.Split('.');
        return parts.Length <= 2 ? host : string.Join('.', parts[^2..]);
    }
}

public class EditorialPlanStep(IAppDb db, AgentRunner agents) : IStepHandler
{
    public StepType Type => StepType.EditorialPlan;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var info = await db.Channels.AsNoTracking().Include(c => c.Niche).FirstAsync(c => c.Id == episode.ChannelId, ct);
        var program = await db.Programs.AsNoTracking().FirstAsync(p => p.Id == episode.ProgramId, ct);
        var claims = await SupportedClaims(db, episode.Id, ct);
        var recent = await db.Episodes.Where(e => e.ChannelId == episode.ChannelId && e.Id != episode.Id).OrderByDescending(e => e.CreatedAt).Take(20).Select(e => e.Title).ToListAsync(ct);
        var plan = await agents.RunAsync<EditorialOutput>(AgentKeys.Editorial, episode, new
        {
            Topic = episode.Title, Claims = claims.Select(c => c.Text), info.Niche!.Audience, info.Niche.Tone, info.Niche.EditorialRule,
            info.Niche.ForbiddenTopics, NoAdvice = info.Niche.IsSensitive, Format = program.Format, RecentTitles = recent, episode.AuthorNote
        }, ct: ct);
        await db.Episodes.Where(e => e.Id == episode.Id).ExecuteUpdateAsync(u => u
            .SetProperty(e => e.Title, plan.Title.Length > 100 ? plan.Title.Substring(0, 100) : plan.Title).SetProperty(e => e.Angle, plan.Angle), ct);
        return new StepOutcome.Done(plan);
    }

    public static Task<List<Claim>> SupportedClaims(IAppDb db, Guid episodeId, CancellationToken ct) =>
        db.Claims.AsNoTracking().Where(c => c.EpisodeId == episodeId && c.Verdict == ClaimVerdict.Supported).OrderBy(c => c.Id).ToListAsync(ct);
}

public record DialogueTurn(string Speaker, int Round, string Text, List<int> Claims);
public record DialogueOutput(List<DialogueTurn> Turns);

/// <summary>Debate Engine. Percorre um plano fixo de rondas; as personagens nunca decidem quando acaba.</summary>
public class DialogueStep(IAppDb db, AgentRunner agents) : IStepHandler
{
    public const int MaxRounds = 5;
    public const int MaxWordsPerTurn = 60;
    public const double RepetitionLimit = 0.6;

    public StepType Type => StepType.Dialogue;
    public TimeSpan Lease => TimeSpan.FromMinutes(60);

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var program = await db.Programs.AsNoTracking().Include(p => p.Characters).ThenInclude(c => c.Character).ThenInclude(c => c!.AiModel).FirstAsync(p => p.Id == episode.ProgramId, ct);
        var niche = await db.Channels.Where(c => c.Id == episode.ChannelId).Select(c => c.Niche!).AsNoTracking().FirstAsync(ct);
        var cast = program.Characters.Select(c => c.Character!).OrderBy(c => c.Seat).ToList();
        if (cast.Count < 2) throw new DomainException($"O programa '{program.Name}' precisa de pelo menos duas personagens.");
        var format = AllowedFormat(program.Format, niche.IsForKids);
        var claims = await EditorialPlanStep.SupportedClaims(db, episode.Id, ct);
        var planJson = await db.Steps.Where(s => s.WorkflowId == step.WorkflowId && s.Type == StepType.EditorialPlan && s.Status == StepStatus.Completed)
            .OrderByDescending(s => s.Revision).Select(s => s.Output).FirstAsync(ct);
        var plan = System.Text.Json.JsonSerializer.Deserialize<EditorialOutput>(planJson, Json.Options)!;

        var turns = new List<DialogueTurn>();
        var rounds = Math.Clamp(program.Rounds, 1, MaxRounds);
        // Num vídeo de um clique, sem modelos próprios por personagem, a conversa vem num só pedido. Poupa quota e tempo.
        if (episode.IsAutomatic && cast.All(c => c.AiModelId is null))
            return new StepOutcome.Done(new DialogueOutput(await WriteAtOnceAsync()));
        for (var round = 1; round <= rounds; round++)
        {
            foreach (var character in cast)
            {
                var note = "";
                for (var attempt = 1; ; attempt++)
                {
                    var turn = await agents.RunAsync<TurnOutput>(AgentKeys.Character, episode, new
                    {
                        Character = new { character.Name, character.Role, character.Personality },
                        Others = cast.Where(c => c.Id != character.Id).Select(c => new { c.Name, c.Role }),
                        Format = format.ToString(), Round = round, Rounds = rounds, episode.Angle,
                        Question = plan.Questions.ElementAtOrDefault(round - 1) ?? episode.Angle,
                        Claims = claims.Select((c, i) => new { Index = i, c.Text }), NoAdvice = niche.IsSensitive,
                        LastTurns = turns.TakeLast(6).Select(t => $"{t.Speaker}: {t.Text}"), MaxWords = MaxWordsPerTurn, Note = note, step.Feedback
                    }, character.AiModel, ct);
                    var problem = Validate(turn, turns, claims.Count);
                    if (problem is null)
                    {
                        turns.Add(new(character.Name, round, turn.Text.Trim(), turn.Claims ?? []));
                        break;
                    }
                    if (attempt == 3) throw new DomainException($"A fala de {character.Name} na ronda {round} foi recusada: {problem}");
                    note = "A fala anterior foi recusada: " + problem;
                }
            }
        }
        return new StepOutcome.Done(new DialogueOutput(turns));

        async Task<List<DialogueTurn>> WriteAtOnceAsync()
        {
            var note = "";
            for (var attempt = 1; ; attempt++)
            {
                var written = await agents.RunAsync<DialogueWriterOutput>(AgentKeys.DialogueWriter, episode, new
                {
                    Cast = cast.Select(c => new { c.Name, c.Role, c.Personality }), Format = format.ToString(), Rounds = rounds, episode.Angle, plan.Questions,
                    Claims = claims.Select((c, i) => new { Index = i, c.Text }), NoAdvice = niche.IsSensitive, MaxWords = MaxWordsPerTurn, episode.AuthorNote, Note = note, step.Feedback
                }, ct: ct);
                var good = new List<DialogueTurn>();
                var problems = new List<string>();
                foreach (var spoken in written.Turns.Take(rounds * cast.Count + 2))
                {
                    var who = cast.FirstOrDefault(c => string.Equals(c.Name, spoken.Speaker.Trim(), StringComparison.OrdinalIgnoreCase));
                    var turn = new TurnOutput(spoken.Text, spoken.Claims?.Where(c => c >= 0 && c < claims.Count).ToList());
                    var problem = who is null ? $"'{spoken.Speaker}' não participa neste programa." : Validate(turn, good, claims.Count);
                    if (problem is null) good.Add(new(who!.Name, good.Count / cast.Count + 1, turn.Text.Trim(), turn.Claims ?? []));
                    else problems.Add(problem);
                }
                // Uma fala má sai; a conversa só volta para trás se ficar curta demais.
                if (good.Count >= Math.Min(4, rounds * cast.Count) && good.Select(t => t.Speaker).Distinct().Count() >= 2) return good;
                if (attempt == 2) throw new DomainException("A conversa ficou curta demais: " + string.Join(" ", problems.Distinct()));
                note = "A versão anterior foi recusada: " + string.Join(" ", problems.Distinct());
            }
        }
    }

    public static DebateFormat AllowedFormat(DebateFormat wanted, bool forKids) => forKids ? DebateFormat.Educational : wanted;

    public static string? Validate(TurnOutput turn, IReadOnlyList<DialogueTurn> previous, int claimCount)
    {
        if (string.IsNullOrWhiteSpace(turn.Text)) return "está vazia.";
        var words = TextTools.WordCount(turn.Text);
        if (words > MaxWordsPerTurn) return $"tem {words} palavras e o máximo é {MaxWordsPerTurn}.";
        if (turn.Claims?.Any(c => c < 0 || c >= claimCount) == true) return "cita uma afirmação que não existe.";
        if (previous.Any(p => TextTools.TermSimilarity(p.Text, turn.Text) > RepetitionLimit)) return "repete uma fala anterior.";
        return null;
    }
}

public class ScriptStep(IAppDb db, AgentRunner agents) : IStepHandler
{
    public const double ReuseLimit = 0.35;
    public StepType Type => StepType.Script;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var claims = await EditorialPlanStep.SupportedClaims(db, episode.Id, ct);
        var channel = await db.Channels.AsNoTracking().Include(c => c.Niche).FirstAsync(c => c.Id == episode.ChannelId, ct);
        var program = await db.Programs.AsNoTracking().Include(p => p.Characters).ThenInclude(c => c.Character).FirstAsync(p => p.Id == episode.ProgramId, ct);
        var dialogueJson = await db.Steps.Where(s => s.WorkflowId == step.WorkflowId && s.Type == StepType.Dialogue && s.Status == StepStatus.Completed)
            .OrderByDescending(s => s.Revision).Select(s => s.Output).FirstAsync(ct);
        var previous = await db.Scripts.AsNoTracking().Where(s => s.EpisodeId == episode.Id).OrderByDescending(s => s.Number).FirstOrDefaultAsync(ct);
        var output = await agents.RunAsync<ScriptOutput>(AgentKeys.Scriptwriter, episode, new
        {
            episode.Title, episode.Angle, episode.AuthorNote, Dialogue = System.Text.Json.JsonDocument.Parse(dialogueJson).RootElement,
            Claims = claims.Select((c, i) => new { Index = i, c.Text }), program.TargetSeconds, channel.Niche!.Audience, channel.Niche.Tone,
            channel.TranslationLanguages, NoAdvice = channel.Niche.IsSensitive, step.Feedback, PreviousVersion = step.Feedback == "" ? null : previous?.PlainText
        }, ct: ct);

        var cast = program.Characters.Select(c => c.Character!.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var script = Build(episode.Id, (previous?.Number ?? 0) + 1, output, claims, cast);
        var others = await db.Scripts.AsNoTracking().Where(s => s.EpisodeId != episode.Id && db.Episodes.Any(e => e.Id == s.EpisodeId && e.ChannelId == episode.ChannelId))
            .OrderByDescending(s => s.CreatedAt).Take(20).ToListAsync(ct);
        var closest = others.Select(o => (o.Title, Score: TextTools.ShingleSimilarity(o.PlainText, script.PlainText))).OrderByDescending(x => x.Score).FirstOrDefault();
        if (closest.Score > ReuseLimit)
            throw new DomainException($"O guião repete {closest.Score:P0} de '{closest.Title}'. O YouTube não monetiza conteúdo repetitivo.");
        db.Scripts.Add(script);
        await db.SaveChangesAsync(ct);
        return new StepOutcome.Done(new { script.Number, script.WordCount, Similarity = closest.Score });
    }

    public static ScriptVersion Build(Guid episodeId, int number, ScriptOutput output, IReadOnlyList<Claim> claims, HashSet<string> cast)
    {
        if (output.Lines.Count < 2) throw new DomainException("O guião tem menos de duas falas.");
        var lines = new List<ScriptLine>();
        foreach (var line in output.Lines)
        {
            var speaker = cast.FirstOrDefault(c => string.Equals(c, line.Speaker.Trim(), StringComparison.OrdinalIgnoreCase));
            if (speaker is null) throw new DomainException($"O guião usa '{line.Speaker}', que não participa neste programa.");
            var ids = (line.Claims ?? []).Where(i => i >= 0 && i < claims.Count).Select(i => claims[i].Id).ToList();
            var kind = Enum.TryParse<VisualKind>(line.Visual?.Kind, true, out var k) ? k : VisualKind.Studio;
            lines.Add(new(speaker, line.Text.Trim(), ids, new Visual(kind, line.Visual?.Heading ?? "", line.Visual?.Items ?? [], line.Visual?.Prompt ?? "")));
        }
        return new ScriptVersion
        {
            EpisodeId = episodeId, Number = number, Title = output.Title.Length > 100 ? output.Title[..100] : output.Title, Description = output.Description ?? "",
            Tags = (output.Tags ?? []).Take(15).ToList(), Lines = lines,
            Translations = (output.Translations ?? []).Where(t => !string.IsNullOrWhiteSpace(t.Value?.Title))
                .ToDictionary(t => t.Key, t => new LocalizedText(t.Value.Title!.Length > 100 ? t.Value.Title[..100] : t.Value.Title, t.Value.Description ?? ""))
        };
    }
}

public partial class ScriptFactCheckStep(IAppDb db, AgentRunner agents) : IStepHandler
{
    public StepType Type => StepType.ScriptFactCheck;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var script = await db.Scripts.AsNoTracking().Where(s => s.EpisodeId == episode.Id).OrderByDescending(s => s.Number).FirstAsync(ct);
        var claims = await EditorialPlanStep.SupportedClaims(db, episode.Id, ct);
        var review = await agents.RunAsync<ScriptReviewOutput>(AgentKeys.ScriptReviewer, episode, new
        {
            Lines = script.Lines.Select((l, i) => new { Line = i + 1, l.Speaker, l.Text }), Claims = claims.Select(c => c.Text)
        }, ct: ct);
        var issues = review.Issues.Concat(UnsupportedNumbers(script, claims)).ToList();
        var output = new { Script = script.Number, Issues = issues };
        var serious = issues.Where(i => i.Serious).ToList();
        if (serious.Count == 0) return new StepOutcome.Done(output);
        var feedback = "Corrige estas falas: " + string.Join("; ", serious.Select(i => $"fala {i.Line}: {i.Problem}"));
        if (step.Revision >= 3) throw new DomainException("O guião continua com erros factuais ao fim de três versões. " + feedback);
        return new StepOutcome.Rewind(StepType.Script, feedback, output);
    }

    /// <summary>Um número que não aparece em nenhuma afirmação confirmada é suspeito. Avisa quem aprova.</summary>
    public static IEnumerable<ScriptIssue> UnsupportedNumbers(ScriptVersion script, IReadOnlyList<Claim> claims)
    {
        var known = claims.SelectMany(c => Numbers().Matches(c.Text).Select(m => m.Value)).ToHashSet();
        for (var i = 0; i < script.Lines.Count; i++)
            foreach (Match m in Numbers().Matches(script.Lines[i].Text))
                if (!known.Contains(m.Value)) yield return new(i + 1, $"o número {m.Value} não consta das afirmações confirmadas", false);
    }

    [GeneratedRegex(@"\d+(?:[.,]\d+)*")]
    private static partial Regex Numbers();
}

/// <summary>Num episódio automático o guião segue sozinho, porque já passou pela revisão factual e o vídeo ainda vai ser aprovado.</summary>
public class ScriptApprovalStep(IAppDb db) : IStepHandler
{
    public StepType Type => StepType.ScriptApproval;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        if (!episode.IsAutomatic) return new StepOutcome.NeedsApproval(ApprovalKind.Script);
        var latest = await db.Scripts.Where(s => s.EpisodeId == episode.Id).MaxAsync(s => s.Number, ct);
        await db.Scripts.Where(s => s.EpisodeId == episode.Id && s.IsApproved && s.Number != latest).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsApproved, false), ct);
        await db.Scripts.Where(s => s.EpisodeId == episode.Id && s.Number == latest).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsApproved, true), ct);
        return new StepOutcome.Done(new { Automatic = true, Script = latest });
    }
}

public class VideoApprovalStep : IStepHandler
{
    public StepType Type => StepType.VideoApproval;
    public Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct) => Task.FromResult<StepOutcome>(new StepOutcome.NeedsApproval(ApprovalKind.Video));
}

public record RenderSpeaker(string Name, string Seat, string Voice);
public record RenderLine(int Number, string Speaker, string Seat, string Text, string Visual, string Heading, List<string> Items, string Prompt);
public record RenderPlan(Guid EpisodeId, string Theme, string Brand, string Title, string Language, List<RenderSpeaker> Speakers, List<RenderLine> Lines);

/// <summary>Scene Generation Planner: decide o motor de cada cena por regras, não por IA.</summary>
public class StoryboardStep(IAppDb db) : IStepHandler
{
    public const double MaxGenerativeShare = 0.2;
    public StepType Type => StepType.Storyboard;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var script = await db.Scripts.AsNoTracking().Where(s => s.EpisodeId == episode.Id && s.IsApproved).OrderByDescending(s => s.Number).FirstOrDefaultAsync(ct)
                     ?? throw new DomainException("Não há guião aprovado.");
        var channel = await db.Channels.AsNoTracking().Include(c => c.Brand).FirstAsync(c => c.Id == episode.ChannelId, ct);
        var cast = await db.ProgramCharacters.AsNoTracking().Where(p => p.ProgramId == episode.ProgramId).Select(p => p.Character!).ToListAsync(ct);
        return new StepOutcome.Done(Plan(episode, script, channel, cast));
    }

    public static RenderPlan Plan(Episode episode, ScriptVersion script, Channel channel, IReadOnlyList<VirtualCharacter> cast)
    {
        var total = script.WordCount;
        var generative = 0;
        var lines = new List<RenderLine>();
        for (var i = 0; i < script.Lines.Count; i++)
        {
            var line = script.Lines[i];
            var visual = line.Visual;
            if (visual.Kind == VisualKind.Generative)
            {
                generative += TextTools.WordCount(line.Text);
                if (generative > total * MaxGenerativeShare) visual = Visual.Studio;
            }
            if (visual.Kind == VisualKind.Card && visual.Heading == "") visual = Visual.Studio;
            var seat = cast.First(c => c.Name.Equals(line.Speaker, StringComparison.OrdinalIgnoreCase)).Seat;
            lines.Add(new(i + 1, line.Speaker, seat, line.Text, visual.Kind.ToString(), visual.Heading, visual.Items ?? [], visual.Prompt));
        }
        return new(episode.Id, channel.Brand!.Theme, channel.Name, script.Title, channel.Language, cast.Select(c => new RenderSpeaker(c.Name, c.Seat, c.Voice)).ToList(), lines);
    }
}

public record RenderJob(Guid StepId, Guid LeaseToken, string OutputFolder, RenderPlan Plan);
public record RenderResult(Guid StepId, Guid LeaseToken, bool Succeeded, string Error, List<RenderedFile>? Files, MediaProbe? Probe, double RenderSeconds, List<string>? Warnings);
public record RenderedFile(string Kind, string Path, string MimeType, string Origin, string License);

public class ProductionStep(IAppDb db) : IStepHandler
{
    public const string JobKey = "media.render";
    public StepType Type => StepType.Production;
    public TimeSpan Lease => TimeSpan.FromHours(3);

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var json = await db.Steps.Where(s => s.WorkflowId == step.WorkflowId && s.Type == StepType.Storyboard && s.Status == StepStatus.Completed)
            .OrderByDescending(s => s.Revision).Select(s => s.Output).FirstAsync(ct);
        var plan = System.Text.Json.JsonSerializer.Deserialize<RenderPlan>(json, Json.Options)!;
        var job = new RenderJob(step.Id, step.LeaseToken!.Value, $"episodes/{episode.Id}/r{step.Revision}", plan);
        db.Outbox.Add(new OutboxMessage { RoutingKey = JobKey, Payload = System.Text.Json.JsonSerializer.Serialize(job, Json.Options) });
        await db.SaveChangesAsync(ct);
        return new StepOutcome.Delegated();
    }
}

public class QualityStep(IAppDb db) : IStepHandler
{
    public StepType Type => StepType.Quality;

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var assets = await db.Assets.AsNoTracking().Where(a => a.EpisodeId == episode.Id).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        var script = await db.Scripts.AsNoTracking().Where(s => s.EpisodeId == episode.Id && s.IsApproved).OrderByDescending(s => s.Number).FirstAsync(ct);
        var checks = Evaluate(assets, script).ToList();
        foreach (var c in checks) db.QualityChecks.Add(new QualityCheck { EpisodeId = episode.Id, StepId = step.Id, Rule = c.Rule, Passed = c.Passed, IsBlocking = c.Blocking, Detail = c.Detail });
        await db.SaveChangesAsync(ct);
        var failed = checks.Where(c => !c.Passed && c.Blocking).ToList();
        if (failed.Count > 0) throw new DomainException("O vídeo não passou no controlo de qualidade: " + string.Join("; ", failed.Select(f => $"{f.Rule} ({f.Detail})")));
        return new StepOutcome.Done(new { Passed = checks.Count(c => c.Passed), Warnings = checks.Count(c => !c.Passed) });
    }

    public record Check(string Rule, bool Passed, bool Blocking, string Detail);

    public static IEnumerable<Check> Evaluate(IReadOnlyList<MediaAsset> assets, ScriptVersion script)
    {
        var video = assets.FirstOrDefault(a => a.Kind == "video");
        var p = video?.Probe;
        yield return new("Ficheiro de vídeo legível", p is not null, true, p is null ? "sem vídeo" : "ok");
        if (p is null) yield break;
        yield return new("Resolução mínima 1080p", Math.Min(p.Width, p.Height) >= 1080, true, $"{p.Width}×{p.Height}");
        yield return new("24 a 30 FPS", p.Fps is >= 23.9 and <= 30.1, true, $"{p.Fps:0.##} FPS");
        yield return new("Com áudio", p.HasAudio, true, p.HasAudio ? "ok" : "sem faixa de áudio");
        var expected = script.WordCount / 2.5;
        yield return new("Duração coerente com o guião", p.DurationSeconds > expected * 0.5 && p.DurationSeconds < expected * 2 + 15, true, $"{p.DurationSeconds:0} s para {script.WordCount} palavras");
        yield return new("Volume perto de −14 LUFS", p.LoudnessLufs is >= -18 and <= -12, false, p.LoudnessLufs is null ? "não medido" : $"{p.LoudnessLufs:0.0} LUFS");
        yield return new("Uma legenda ou mais por fala", p.SubtitleCount >= script.Lines.Count, true, $"{p.SubtitleCount} legendas para {script.Lines.Count} falas");
        var unlicensed = assets.Where(a => a.License == "" || a.Origin == "").Select(a => a.Kind).Distinct().ToList();
        yield return new("Origem e licença registadas", unlicensed.Count == 0, true, unlicensed.Count == 0 ? "ok" : "em falta: " + string.Join(", ", unlicensed));
    }
}

public class PublishStep(IAppDb db, IVideoPublisher publisher, IObjectStorage storage, SchedulingService scheduling, PublishingOptions options, TimeProvider clock) : IStepHandler
{
    public static readonly TimeSpan MinimumLead = TimeSpan.FromMinutes(20);
    public StepType Type => StepType.Publish;
    public TimeSpan Lease => TimeSpan.FromHours(2);

    public async Task<StepOutcome> RunAsync(StepExecution step, Episode episode, CancellationToken ct)
    {
        var channel = await db.Channels.AsNoTracking().FirstAsync(c => c.Id == episode.ChannelId, ct);
        var script = await db.Scripts.AsNoTracking().Where(s => s.EpisodeId == episode.Id && s.IsApproved).OrderByDescending(s => s.Number).FirstAsync(ct);
        var publishAt = episode.PublishAt;
        // Quem falhou a hora perde o espaço. Nunca é publicado no passado, porque o YouTube publicaria de imediato.
        if (publishAt is not null && publishAt < clock.GetUtcNow() + MinimumLead)
            publishAt = await scheduling.NextFreeSlotAsync(episode, clock.GetUtcNow() + MinimumLead, ct);

        // Sem hora marcada, o vídeo ficaria privado para sempre. Um automático sai pouco depois de ser aprovado.
        if (publishAt is null && episode.IsAutomatic && options.IsLive) publishAt = clock.GetUtcNow() + MinimumLead + TimeSpan.FromMinutes(5);

        var job = await db.PublishingJobs.FirstOrDefaultAsync(j => j.EpisodeId == episode.Id && j.Format == "longo", ct);
        if (job is null) db.PublishingJobs.Add(job = new PublishingJob { EpisodeId = episode.Id });
        if (job.ExternalId != "") return new StepOutcome.Done(new { job.ExternalId, job.Url, Repeated = true });
        job.PublishAt = publishAt;

        if (!options.IsLive)
        {
            job.Status = PublishingStatus.Simulated;
            await Finish(episode, publishAt, EpisodeStatus.ReadyToPublish, ct);
            return new StepOutcome.Done(new { Simulated = true, PublishAt = publishAt });
        }

        if (episode.UsedSimulation) throw new DomainException("Este episódio usou um modelo simulado e não pode ser publicado.");
        if (episode.ContainsSyntheticMedia is null || episode.MadeForKids is null) throw new DomainException("Falta declarar o conteúdo sintético e o público infantil.");
        var account = await db.PlatformAccounts.FirstOrDefaultAsync(a => a.ChannelId == channel.Id && a.Platform == "YouTube", ct)
                      ?? throw new DomainException($"O canal '{channel.Name}' não tem conta YouTube ligada.");
        var video = await LatestAsync(episode.Id, "video", ct) ?? throw new DomainException("Falta o ficheiro de vídeo.");
        var thumb = await LatestAsync(episode.Id, "thumbnail", ct);
        var captions = await LatestAsync(episode.Id, "legendas", ct);
        job.Status = PublishingStatus.Uploading;
        job.PlatformAccountId = account.Id;
        await db.SaveChangesAsync(ct);

        var result = await publisher.PublishAsync(account, new PublishRequest(
            episode.Id, storage.PhysicalPath(video.StoragePath), thumb is null ? null : storage.PhysicalPath(thumb.StoragePath),
            script.Title, script.Description, script.Tags, channel.Language, script.Translations,
            captions is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [channel.Language] = storage.PhysicalPath(captions.StoragePath) },
            publishAt, episode.ContainsSyntheticMedia.Value, episode.MadeForKids.Value), ct);
        job.ExternalId = result.ExternalId;
        job.Url = result.Url;
        job.Status = publishAt is null ? PublishingStatus.Published : PublishingStatus.Scheduled;
        account.LastUsedAt = clock.GetUtcNow();
        await Finish(episode, publishAt, publishAt is null ? EpisodeStatus.Published : EpisodeStatus.Scheduled, ct);
        return new StepOutcome.Done(result);
    }

    private Task<MediaAsset?> LatestAsync(Guid episodeId, string kind, CancellationToken ct) =>
        db.Assets.AsNoTracking().Where(a => a.EpisodeId == episodeId && a.Kind == kind).OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync(ct);

    private async Task Finish(Episode episode, DateTimeOffset? publishAt, EpisodeStatus status, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        await db.Episodes.Where(e => e.Id == episode.Id).ExecuteUpdateAsync(u => u.SetProperty(e => e.Status, status).SetProperty(e => e.PublishAt, publishAt), ct);
    }
}
