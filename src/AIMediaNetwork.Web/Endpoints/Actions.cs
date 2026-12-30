using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Data;
using AIMediaNetwork.Infrastructure.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AIMediaNetwork.Web.Endpoints;

/// <summary>Ações dos formulários. Cada uma valida, grava, regista na auditoria e volta à página com uma mensagem.</summary>
public static class Actions
{
    public static void MapActions(this IEndpointRouteBuilder app)
    {
        var edit = app.MapGroup("/acoes").RequireAuthorization("Editar").WithMetadata(new RequireAntiforgeryTokenAttribute()).AddEndpointFilter(Guard);
        var produce = app.MapGroup("/acoes").RequireAuthorization("Produzir").WithMetadata(new RequireAntiforgeryTokenAttribute()).AddEndpointFilter(Guard);
        var approve = app.MapGroup("/acoes").RequireAuthorization("Aprovar").WithMetadata(new RequireAntiforgeryTokenAttribute()).AddEndpointFilter(Guard);
        var admin = app.MapGroup("/acoes").RequireAuthorization("Admin").WithMetadata(new RequireAntiforgeryTokenAttribute()).AddEndpointFilter(Guard);

        // Nichos, canais e programas
        edit.MapPost("/nichos", async (HttpContext http, [FromForm] NicheForm f, AppDb db, CancellationToken ct) =>
        {
            var network = await db.Networks.FirstAsync(ct);
            var niche = f.Id is null ? new Niche { NetworkId = network.Id, Name = "" } : await db.Niches.FirstAsync(n => n.Id == f.Id, ct);
            if (f.Id is null) db.Niches.Add(niche);
            niche.Name = Required(f.Name, "nome");
            niche.Description = f.Description ?? "";
            niche.Audience = f.Audience ?? "";
            niche.Tone = f.Tone ?? "";
            niche.EditorialRule = f.EditorialRule ?? "";
            niche.Keywords = Lines(f.Keywords, ',');
            niche.ForbiddenTopics = Lines(f.ForbiddenTopics, ',');
            niche.FeedUrls = Lines(f.FeedUrls, '\n');
            if (niche.FeedUrls.Any(u => !u.StartsWith("https://"))) throw new DomainException("As fontes têm de começar por https://.");
            niche.RequiresTwoSources = f.RequiresTwoSources;
            niche.IsForKids = f.IsForKids;
            niche.IsSensitive = f.IsSensitive;
            await Save(db, http, "Gravou nicho", niche.Name, ct);
            return Flash.Ok(http, $"/nichos/{niche.Id}", "Nicho gravado.");
        });
        edit.MapPost("/nichos/{id:guid}/testar", async (Guid id, HttpContext http, AppDb db, IFeedReader feeds, CancellationToken ct) =>
        {
            var niche = await db.Niches.FirstAsync(n => n.Id == id, ct);
            var results = new List<string>();
            foreach (var url in niche.FeedUrls)
            {
                try { results.Add($"{new Uri(url).Host}: {(await feeds.ReadAsync(url, ct)).Count} notícias"); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { results.Add($"{url}: falhou ({ex.Message})"); }
            }
            return Flash.Ok(http, $"/nichos/{id}", results.Count == 0 ? "Este nicho ainda não tem fontes." : string.Join(" · ", results));
        });
        edit.MapPost("/nichos/{id:guid}/pesquisar", async (Guid id, HttpContext http, TrendService trends, CancellationToken ct) =>
            Flash.Ok(http, $"/tendencias?nicho={id}", $"{await trends.DiscoverAsync(id, ct)} temas novos."));

        edit.MapPost("/canais", async (HttpContext http, [FromForm] ChannelForm f, AppDb db, CancellationToken ct) =>
        {
            var network = await db.Networks.FirstAsync(ct);
            var channel = f.Id is null ? new Channel { NetworkId = network.Id, Name = "" } : await db.Channels.FirstAsync(c => c.Id == f.Id, ct);
            if (f.Id is null) db.Channels.Add(channel);
            channel.Name = Required(f.Name, "nome");
            channel.BrandId = f.BrandId;
            if (f.Id is not null && channel.NicheId != f.NicheId && await db.Episodes.AnyAsync(e => e.ChannelId == f.Id, ct)) throw new DomainException("O canal já tem episódios. Cria outro canal para o novo nicho.");
            channel.NicheId = f.NicheId;
            channel.Language = Required(f.Language, "língua");
            channel.TranslationLanguages = Lines(f.TranslationLanguages, ',');
            channel.MonthlyBudget = Money(f.MonthlyBudget);
            channel.IsActive = f.IsActive;
            await Save(db, http, "Gravou canal", channel.Name, ct);
            return Flash.Ok(http, $"/canais/{channel.Id}", "Canal gravado.");
        });

        edit.MapPost("/programas", async (HttpContext http, [FromForm] ProgramForm f, AppDb db, CancellationToken ct) =>
        {
            var network = await db.Networks.FirstAsync(ct);
            var program = f.Id is null ? new TvProgram { NetworkId = network.Id, Name = "" } : await db.Programs.Include(p => p.Channels).Include(p => p.Characters).FirstAsync(p => p.Id == f.Id, ct);
            if (f.Id is null) db.Programs.Add(program);
            program.Name = Required(f.Name, "nome");
            program.Description = f.Description ?? "";
            program.Format = f.Format;
            program.TargetSeconds = Math.Clamp(f.TargetSeconds, 30, 1800);
            program.Rounds = Math.Clamp(f.Rounds, 1, DialogueStep.MaxRounds);
            program.EpisodeBudget = Money(f.EpisodeBudget);
            var cast = await db.Characters.Where(c => f.CharacterIds.Contains(c.Id)).ToListAsync(ct);
            if (cast.Count != 2 || cast.Select(c => c.Seat).Distinct().Count() != 2) throw new DomainException("Escolhe duas personagens, uma do lugar A e outra do lugar B.");
            if (cast.Select(c => c.BrandId).Distinct().Count() > 1) throw new DomainException("As duas personagens têm de ser da mesma marca, porque partilham o estúdio.");
            if (f.ChannelIds.Length == 0) throw new DomainException("Escolhe pelo menos um canal.");
            foreach (var old in program.Channels.Where(c => !f.ChannelIds.Contains(c.ChannelId)).ToList())
            {
                if (await db.Episodes.AnyAsync(e => e.ProgramId == program.Id && e.ChannelId == old.ChannelId, ct)) throw new DomainException("Não podes tirar o programa de um canal onde já tem episódios.");
                program.Channels.Remove(old);
            }
            foreach (var id in f.ChannelIds.Where(id => program.Channels.All(c => c.ChannelId != id))) program.Channels.Add(new ChannelProgram { ChannelId = id, ProgramId = program.Id });
            program.Characters.RemoveAll(c => cast.All(x => x.Id != c.CharacterId));
            foreach (var c in cast.Where(c => program.Characters.All(x => x.CharacterId != c.Id))) program.Characters.Add(new ProgramCharacter { ProgramId = program.Id, CharacterId = c.Id });
            await Save(db, http, "Gravou programa", program.Name, ct);
            return Flash.Ok(http, $"/programas/{program.Id}", "Programa gravado.");
        });

        edit.MapPost("/grelha", async (HttpContext http, [FromForm] SlotForm f, SchedulingService scheduling, AppDb db, CancellationToken ct) =>
        {
            await scheduling.AddSlotAsync(f.ChannelId, f.ProgramId, f.Day, f.Time, f.Duration, ct);
            await Save(db, http, "Adicionou à grelha", $"dia {f.Day + 1}, {f.Time:HH:mm}", ct);
            return Flash.Ok(http, $"/grelha?canal={f.ChannelId}", "Espaço adicionado.");
        });
        edit.MapPost("/grelha/{id:guid}/remover", async (Guid id, HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var slot = await db.Slots.FirstAsync(s => s.Id == id, ct);
            db.Slots.Remove(slot);
            await Save(db, http, "Removeu da grelha", $"dia {slot.DayIndex + 1}, {slot.LocalTime:HH:mm}", ct);
            return Flash.Ok(http, $"/grelha?canal={slot.ChannelId}", "Espaço removido.");
        });

        // O caminho simples: um clique cria o vídeo com a tendência do dia.
        edit.MapPost("/videos", async (HttpContext http, [FromForm] Guid channelId, [FromForm] string? note, QuickVideoService videos, AppDb db, CancellationToken ct) =>
        {
            var episode = await videos.CreateAsync(channelId, note ?? "", ct);
            await Save(db, http, "Criou vídeo", episode.Title, ct);
            return Flash.Ok(http, "/", $"Tendência escolhida: {episode.Title}. O vídeo está a ser feito.");
        });
        approve.MapPost("/episodios/{id:guid}/publicado", async (Guid id, HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var episode = await db.Episodes.FirstAsync(e => e.Id == id, ct);
            if (episode.Status != EpisodeStatus.ReadyToPublish) throw new DomainException("Só um vídeo aprovado pode ser marcado como publicado.");
            episode.Status = EpisodeStatus.Published;
            await Save(db, http, "Marcou como publicado", episode.Title, ct);
            return Flash.Ok(http, "/", "Marcado como publicado.");
        });

        // Temas e episódios
        edit.MapPost("/temas", async (HttpContext http, [FromForm] TopicForm f, TopicService topics, CancellationToken ct) =>
        {
            await topics.CreateAsync(f.NicheId, f.Title ?? "", f.Summary ?? "", Lines(f.Sources, '\n'), ct);
            return Flash.Ok(http, $"/tendencias?nicho={f.NicheId}", "Tema criado.");
        });
        edit.MapPost("/temas/{id:guid}/descartar", async (Guid id, HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var topic = await db.Topics.FirstAsync(t => t.Id == id, ct);
            if (topic.Status != TopicStatus.New) throw new DomainException("Este tema já foi usado.");
            topic.Status = TopicStatus.Discarded;
            await Save(db, http, "Descartou tema", topic.Title, ct);
            return Flash.Ok(http, $"/tendencias?nicho={topic.NicheId}", "Tema descartado.");
        });
        edit.MapPost("/temas/{id:guid}/produzir", async (Guid id, HttpContext http, [FromForm] string destino, AppDb db, EpisodeService episodes, SchedulingService scheduling, CancellationToken ct) =>
        {
            var parts = destino.Split('|');
            var episode = await episodes.CreateAsync(id, Guid.Parse(parts[0]), Guid.Parse(parts[1]), null, ct);
            episode.PublishAt = await scheduling.NextFreeSlotAsync(episode, DateTimeOffset.UtcNow.AddHours(6), ct);
            await Save(db, http, "Criou episódio", episode.Title, ct);
            return Flash.Ok(http, $"/episodios/{episode.Id}", "Episódio criado. A investigação já começou.");
        });
        produce.MapPost("/episodios/{id:guid}/cancelar", async (Guid id, HttpContext http, WorkflowEngine engine, AppDb db, CancellationToken ct) =>
        {
            await engine.CancelAsync(id, ct);
            await Save(db, http, "Cancelou episódio", id.ToString(), ct);
            return Flash.Ok(http, $"/episodios/{id}", "Episódio cancelado.");
        });
        produce.MapPost("/etapas/{id:guid}/repetir", async (Guid id, HttpContext http, WorkflowEngine engine, AppDb db, CancellationToken ct) =>
        {
            await engine.RetryAsync(id, ct);
            var episode = await db.Steps.Where(s => s.Id == id).Select(s => s.Workflow!.EpisodeId).FirstAsync(ct);
            return Flash.Ok(http, $"/episodios/{episode}", "A etapa vai correr outra vez.");
        });
        edit.MapPost("/episodios/{id:guid}/guiao", async (Guid id, HttpContext http, EpisodeService episodes, CancellationToken ct) =>
        {
            var form = await http.Request.ReadFormAsync(ct);
            var version = await episodes.SaveScriptAsync(id, form["title"].ToString(), form["description"].ToString(), form["line"].Select(l => l ?? "").ToList(), http.User.Identity!.Name!, ct);
            return Flash.Ok(http, $"/episodios/{id}", $"Guião gravado como versão {version.Number}.");
        });

        // Aprovações
        approve.MapPost("/aprovacoes/{id:guid}/guiao", async (Guid id, HttpContext http, [FromForm] string? authorNote, ApprovalService approvals, AppDb db, CancellationToken ct) =>
        {
            await approvals.ApproveScriptAsync(id, authorNote ?? "", http.User.Identity!.Name!, ct);
            return Flash.Ok(http, await EpisodeUrl(db, id, ct), "Guião aprovado. A produção começou.");
        });
        approve.MapPost("/aprovacoes/{id:guid}/video", async (Guid id, HttpContext http, [FromForm] string? synthetic, [FromForm] string? kids, ApprovalService approvals, AppDb db, CancellationToken ct) =>
        {
            if (synthetic is null || kids is null) throw new DomainException("Responde às duas perguntas antes de aprovar.");
            await approvals.ApproveVideoAsync(id, synthetic == "sim", kids == "sim", http.User.Identity!.Name!, ct);
            return Flash.Ok(http, await EpisodeUrl(db, id, ct), "Vídeo aprovado.");
        });
        approve.MapPost("/aprovacoes/{id:guid}/corrigir", async (Guid id, HttpContext http, [FromForm] StepType target, [FromForm] string? comment, ApprovalService approvals, AppDb db, CancellationToken ct) =>
        {
            await approvals.RejectAsync(id, target, comment ?? "", http.User.Identity!.Name!, ct);
            return Flash.Ok(http, await EpisodeUrl(db, id, ct), "Correção pedida.");
        });

        // Personagens, agentes, modelos e workers
        edit.MapPost("/personagens/{id:guid}", async (Guid id, HttpContext http, [FromForm] CharacterForm f, AppDb db, CancellationToken ct) =>
        {
            var c = await db.Characters.FirstAsync(x => x.Id == id, ct);
            c.Name = Required(f.Name, "nome");
            c.Role = f.Role ?? "";
            c.Personality = f.Personality ?? "";
            c.Voice = Required(f.Voice, "voz");
            c.VoiceLicense = Required(f.VoiceLicense, "licença da voz");
            c.AiModelId = f.AiModelId;
            c.Version++;
            await Save(db, http, "Gravou personagem", $"{c.Name} v{c.Version}", ct);
            return Flash.Ok(http, "/personagens", $"{c.Name} gravada.");
        });
        admin.MapPost("/modelos", async (HttpContext http, [FromForm] ModelForm f, AppDb db, CancellationToken ct) =>
        {
            var model = f.Id is null ? new AiModel { Name = "" } : await db.AiModels.FirstAsync(m => m.Id == f.Id, ct);
            if (f.Id is null) db.AiModels.Add(model);
            model.Provider = f.Provider;
            model.Name = Required(f.Name, "identificador do modelo");
            model.InputPricePerMillion = Money(f.InputPrice);
            model.OutputPricePerMillion = Money(f.OutputPrice);
            model.IsEnabled = f.IsEnabled;
            if (model.Provider != AiProviderKind.Simulated && model.InputPricePerMillion + model.OutputPricePerMillion == 0) throw new DomainException("Indica os preços. Sem eles, os orçamentos não protegem nada.");
            await Save(db, http, "Gravou modelo", $"{model.Provider}/{model.Name}", ct);
            return Flash.Ok(http, "/modelos", "Modelo gravado.");
        });
        admin.MapPost("/agentes/{id:guid}", async (Guid id, HttpContext http, [FromForm] AgentForm f, AppDb db, CancellationToken ct) =>
        {
            var agent = await db.Agents.Include(a => a.Prompts).FirstAsync(a => a.Id == id, ct);
            agent.AiModelId = f.AiModelId;
            agent.MaxOutputTokens = Math.Clamp(f.MaxOutputTokens, 100, 32000);
            agent.TimeoutSeconds = Math.Clamp(f.TimeoutSeconds, 10, 280);
            agent.IsEnabled = f.IsEnabled;
            var active = agent.Prompts.First(p => p.IsActive);
            var text = Required(f.SystemPrompt, "prompt").Replace("\r\n", "\n");
            if (text != active.SystemPrompt.Replace("\r\n", "\n").Trim())
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                active.IsActive = false;
                await db.SaveChangesAsync(ct);
                db.Prompts.Add(new PromptVersion { AgentId = agent.Id, Number = agent.Prompts.Max(p => p.Number) + 1, SystemPrompt = text, IsActive = true });
                await Save(db, http, "Nova versão de prompt", agent.Name, ct);
                await transaction.CommitAsync(ct);
            }
            else await Save(db, http, "Gravou agente", agent.Name, ct);
            return Flash.Ok(http, $"/agentes/{id}", "Agente gravado.");
        });
        produce.MapPost("/workers/{id:guid}/correr", async (Guid id, HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var w = await db.Workers.FirstAsync(x => x.Id == id, ct);
            if (w.Cron == "") throw new DomainException("Este worker só reage a eventos.");
            w.RunRequested = true;
            await Save(db, http, "Correu worker à mão", w.Name, ct);
            return Flash.Ok(http, "/workers", $"{w.Name} vai correr dentro de segundos.");
        });
        admin.MapPost("/workers/{id:guid}", async (Guid id, HttpContext http, [FromForm] WorkerForm f, AppDb db, CancellationToken ct) =>
        {
            var w = await db.Workers.FirstAsync(x => x.Id == id, ct);
            if (w.Cron != "")
            {
                try { SchedulingService.NextRun(Required(f.Cron, "horário"), "Europe/Lisbon", DateTimeOffset.UtcNow); }
                catch (Cronos.CronFormatException) { throw new DomainException("O horário não é uma expressão cron válida. Exemplo: 0 5 * * * corre todos os dias às 05:00."); }
                w.Cron = f.Cron!.Trim();
                w.NextRunAt = null;
            }
            w.IsEnabled = f.IsEnabled;
            w.MaxConcurrency = Math.Clamp(f.MaxConcurrency, 1, 16);
            await Save(db, http, w.IsEnabled ? "Gravou worker" : "Desligou worker", w.Name, ct);
            return Flash.Ok(http, "/workers", $"{w.Name} gravado.");
        });

        // Administração
        admin.MapPost("/utilizadores", async (HttpContext http, [FromForm] UserForm f, AppDb db, CancellationToken ct) =>
        {
            if (!Roles.All.Contains(f.Role)) throw new DomainException("O papel não existe.");
            if ((f.Password?.Length ?? 0) < 12) throw new DomainException("A palavra-passe tem de ter pelo menos 12 caracteres.");
            var email = Required(f.Email, "email").ToLowerInvariant();
            db.Users.Add(new AppUser { Email = email, PasswordHash = Passwords.Hash(f.Password!), Role = f.Role });
            await Save(db, http, "Criou utilizador", $"{email} ({f.Role})", ct);
            return Flash.Ok(http, "/utilizadores", "Utilizador criado.");
        });
        admin.MapPost("/utilizadores/{id:guid}/estado", async (Guid id, HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var user = await db.Users.FirstAsync(u => u.Id == id, ct);
            if (user.Email == http.User.Identity!.Name) throw new DomainException("Não podes desativar a tua própria conta.");
            user.IsActive = !user.IsActive;
            await Save(db, http, user.IsActive ? "Ativou utilizador" : "Desativou utilizador", user.Email, ct);
            return Flash.Ok(http, "/utilizadores", "Conta atualizada.");
        });
        admin.MapPost("/definicoes", async (HttpContext http, [FromForm] SettingsForm f, AppDb db, CancellationToken ct) =>
        {
            var network = await db.Networks.FirstAsync(ct);
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(f.TimeZone ?? "", out _)) throw new DomainException("O fuso horário não existe. Exemplo: Europe/Lisbon.");
            network.Name = Required(f.Name, "nome");
            network.TimeZone = f.TimeZone!;
            network.MonthlyBudget = Money(f.MonthlyBudget);
            await db.Workers.ExecuteUpdateAsync(u => u.SetProperty(w => w.NextRunAt, (DateTimeOffset?)null), ct);
            await Save(db, http, "Gravou definições", network.Name, ct);
            return Flash.Ok(http, "/definicoes", "Definições gravadas.");
        });
        admin.MapPost("/contas/{id:guid}/desligar", async (Guid id, HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var account = await db.PlatformAccounts.FirstAsync(a => a.Id == id, ct);
            db.PlatformAccounts.Remove(account);
            await Save(db, http, "Desligou conta YouTube", account.DisplayName, ct);
            return Flash.Ok(http, "/contas", "Conta desligada.");
        });
    }

    /// <summary>Um erro de negócio volta à página de origem com a explicação, em vez de uma página de erro.</summary>
    private static async ValueTask<object?> Guard(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        // Vale também para formulários sem campos, onde a verificação automática não corre.
        if (http.Features.Get<IAntiforgeryValidationFeature>() is not { IsValid: true }) return Flash.Error(http, Back(http), "A página expirou. Tenta outra vez.");
        try { return await next(context); }
        catch (DomainException ex) { return Flash.Error(http, Back(http), ex.Message); }
        catch (DbUpdateConcurrencyException) { return Flash.Error(http, Back(http), "Outra pessoa alterou isto entretanto. Vê a versão atual e tenta de novo."); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg)
        {
            var text = pg.SqlState switch
            {
                PostgresErrorCodes.UniqueViolation => "Já existe um registo igual.",
                PostgresErrorCodes.ExclusionViolation => "Este horário já está ocupado neste canal.",
                PostgresErrorCodes.ForeignKeyViolation => "Há outros registos que dependem deste.",
                _ => null
            };
            if (text is null) throw;
            return Flash.Error(http, Back(http), text);
        }
    }

    private static string Back(HttpContext http) =>
        Uri.TryCreate(http.Request.Headers.Referer.ToString(), UriKind.Absolute, out var from) && from.Authority == http.Request.Host.Value ? from.PathAndQuery : "/";

    private static async Task<string> EpisodeUrl(AppDb db, Guid approvalId, CancellationToken ct) => $"/episodios/{await db.Approvals.Where(a => a.Id == approvalId).Select(a => a.EpisodeId).FirstAsync(ct)}";

    private static async Task Save(AppDb db, HttpContext http, string action, string target, CancellationToken ct)
    {
        db.AuditLogs.Add(new AuditLog { UserName = http.User.Identity?.Name ?? "?", Action = action, Target = target });
        await db.SaveChangesAsync(ct);
    }

    private static string Required(string? value, string field) => string.IsNullOrWhiteSpace(value) ? throw new DomainException($"Falta preencher: {field}.") : value.Trim();
    private static List<string> Lines(string? value, char separator) => (value ?? "").Split([separator, '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
    private static decimal Money(string? value) =>
        decimal.TryParse((value ?? "").Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : throw new DomainException($"'{value}' não é um valor válido.");
}

public class NicheForm { public Guid? Id { get; set; } public string? Name { get; set; } public string? Description { get; set; } public string? Audience { get; set; } public string? Tone { get; set; } public string? EditorialRule { get; set; } public string? Keywords { get; set; } public string? ForbiddenTopics { get; set; } public string? FeedUrls { get; set; } public bool RequiresTwoSources { get; set; } public bool IsForKids { get; set; } public bool IsSensitive { get; set; } }
public class ChannelForm { public Guid? Id { get; set; } public string? Name { get; set; } public Guid BrandId { get; set; } public Guid NicheId { get; set; } public string? Language { get; set; } public string? TranslationLanguages { get; set; } public string? MonthlyBudget { get; set; } public bool IsActive { get; set; } }
public class ProgramForm { public Guid? Id { get; set; } public string? Name { get; set; } public string? Description { get; set; } public DebateFormat Format { get; set; } public int TargetSeconds { get; set; } public int Rounds { get; set; } public string? EpisodeBudget { get; set; } public Guid[] ChannelIds { get; set; } = []; public Guid[] CharacterIds { get; set; } = []; }
public class SlotForm { public Guid ChannelId { get; set; } public Guid ProgramId { get; set; } public int Day { get; set; } public TimeOnly Time { get; set; } public int Duration { get; set; } }
public class TopicForm { public Guid NicheId { get; set; } public string? Title { get; set; } public string? Summary { get; set; } public string? Sources { get; set; } }
public class CharacterForm { public string? Name { get; set; } public string? Role { get; set; } public string? Personality { get; set; } public string? Voice { get; set; } public string? VoiceLicense { get; set; } public Guid? AiModelId { get; set; } }
public class ModelForm { public Guid? Id { get; set; } public AiProviderKind Provider { get; set; } public string? Name { get; set; } public string? InputPrice { get; set; } public string? OutputPrice { get; set; } public bool IsEnabled { get; set; } }
public class AgentForm { public Guid AiModelId { get; set; } public int MaxOutputTokens { get; set; } public int TimeoutSeconds { get; set; } public bool IsEnabled { get; set; } public string? SystemPrompt { get; set; } }
public class WorkerForm { public string? Cron { get; set; } public bool IsEnabled { get; set; } public int MaxConcurrency { get; set; } = 1; }
public class UserForm { public string? Email { get; set; } public string? Password { get; set; } public string Role { get; set; } = Roles.Reader; }
public class SettingsForm { public string? Name { get; set; } public string? TimeZone { get; set; } public string? MonthlyBudget { get; set; } }

public static class Media
{
    public static void MapMedia(this IEndpointRouteBuilder app) =>
        app.MapGet("/media/{id:guid}", async (Guid id, AppDb db, IObjectStorage storage, CancellationToken ct) =>
        {
            var asset = await db.Assets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
            return asset is null || !storage.Exists(asset.StoragePath) ? Results.NotFound() : Results.File(storage.PhysicalPath(asset.StoragePath), asset.MimeType, enableRangeProcessing: true);
        }).RequireAuthorization();
}
