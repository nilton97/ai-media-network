using System.Text.Json;
using AIMediaNetwork.AI;
using AIMediaNetwork.Application;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Application.Agents;
using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure;
using AIMediaNetwork.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace AIMediaNetwork.IntegrationTests;

/// <summary>Uma base de dados PostgreSQL nova por teste. Precisa de AMN_TEST_DATABASE com permissão para criar bases.</summary>
public sealed class World : IAsyncDisposable
{
    public const string Note = "Na minha experiência, o que conta é perceber quem fica com o trabalho que o robô deixa a meio, todos os dias.";
    public ServiceProvider Services { get; private set; } = null!;
    public FakePages Pages { get; } = new();
    public FakePublisher Publisher { get; } = new();
    public Clock Time { get; } = new();
    private string name = "", server = "";

    public static async Task<World> CreateAsync(string mode = "Simulado")
    {
        var world = new World
        {
            server = Environment.GetEnvironmentVariable("AMN_TEST_DATABASE") ?? "Host=localhost;Username=postgres;Password=postgres",
            name = "amn_test_" + Guid.NewGuid().ToString("N")[..12]
        };
        await world.AdminAsync($"create database {world.name}");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = $"{world.server};Database={world.name}", ["Storage:Root"] = Path.Combine(Path.GetTempPath(), world.name),
            ["Admin:Email"] = "a@b.pt", ["Admin:Password"] = "palavra-de-teste", ["Publishing:Mode"] = mode
        }).Build();
        var services = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(configuration);
        services.AddApplication().AddInfrastructure(configuration);
        services.AddSingleton<TimeProvider>(world.Time);
        services.AddSingleton<ITextModel, SimulatedModel>();
        services.AddSingleton<IPageReader>(world.Pages).AddSingleton<IVideoPublisher>(world.Publisher).AddSingleton<IFeedReader>(world.Pages);
        world.Services = services.BuildServiceProvider();
        await world.Services.GetRequiredService<Migrator>().RunAsync();
        await world.Use<Seeder>(s => s.RunAsync());
        return world;
    }

    public async Task Use<T>(Func<T, Task> work) where T : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<T>());
    }

    public async Task<R> Get<T, R>(Func<T, Task<R>> work) where T : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<T>());
    }

    public async Task<Episode> NewEpisodeAsync(string channelName = "FutureVerse Robôs", string title = "Robôs aprendem a dobrar toalhas em casa", string url = "https://exemplo.org/robos")
    {
        var (niche, channel, program) = await Get<AppDb, (Guid, Guid, Guid)>(async db =>
        {
            var c = await db.Channels.Include(x => x.Programs).FirstAsync(x => x.Name == channelName);
            return (c.NicheId, c.Id, c.Programs[0].ProgramId);
        });
        var topic = await Get<TopicService, Topic>(t => t.CreateAsync(niche, title, "", [url], default));
        return await Get<EpisodeService, Episode>(e => e.CreateAsync(topic.Id, channel, program, null, default));
    }

    /// <summary>Faz o papel da fila: processa as etapas pendentes até não haver nenhuma.</summary>
    public async Task RunAsync(Guid episodeId)
    {
        for (var i = 0; i < 40; i++)
        {
            var id = await Get<AppDb, Guid?>(db => db.Steps.Where(s => s.Workflow!.EpisodeId == episodeId && s.Status == StepStatus.Pending).Select(s => (Guid?)s.Id).FirstOrDefaultAsync());
            if (id is null) return;
            await Use<StepProcessor>(p => p.ProcessAsync(id.Value, default));
        }
        throw new InvalidOperationException("O workflow não parou.");
    }

    public Task<StepExecution> LastStepAsync(Guid episodeId) => Get<AppDb, StepExecution>(db => db.Steps.AsNoTracking().Where(s => s.Workflow!.EpisodeId == episodeId).OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id).FirstAsync());
    public async Task<ApprovalTask> PendingAsync(Guid episodeId)
    {
        var approval = await Get<AppDb, ApprovalTask?>(db => db.Approvals.AsNoTracking().FirstOrDefaultAsync(a => a.EpisodeId == episodeId && a.Status == ApprovalStatus.Pending));
        if (approval is not null) return approval;
        var step = await LastStepAsync(episodeId);
        throw new InvalidOperationException($"Não há aprovação pendente. Última etapa: {step.Type} {step.Status} {step.Error}");
    }

    /// <summary>Responde como o serviço Python, sem renderizar.</summary>
    public async Task RenderAsync(Guid episodeId, bool ok = true)
    {
        var step = await LastStepAsync(episodeId);
        var words = await Get<AppDb, int>(async db => (await db.Scripts.AsNoTracking().FirstAsync(s => s.EpisodeId == episodeId && s.IsApproved)).WordCount);
        await Use<RenderResultService>(r => r.HandleAsync(new(step.Id, step.LeaseToken!.Value, ok, ok ? "" : "GPU em baixo",
            [new("video", $"episodes/{episodeId}/video.mp4", "video/mp4", "teste", "própria"), new("legendas", "x.srt", "text/plain", "teste", "própria")],
            new(1920, 1080, 30, words / 2.5 + 5, true, -14, 60), 10, []), default));
    }

    public async Task ToVideoApprovalAsync(Guid episodeId)
    {
        await RunAsync(episodeId);
        await Use<ApprovalService>(async a => await a.ApproveScriptAsync((await PendingAsync(episodeId)).Id, Note, "eu", default));
        await RunAsync(episodeId);
        await RenderAsync(episodeId);
        await RunAsync(episodeId);
    }

    private async Task AdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(server + ";Database=postgres;Pooling=false");
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        await AdminAsync($"drop database {name} with (force)");
    }
}

public class Clock : TimeProvider
{
    public TimeSpan Offset { get; set; }
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
}

public class FakePages : IPageReader, IFeedReader
{
    public bool Down { get; set; }
    public List<FeedItem> Feed { get; } = [];
    public Dictionary<string, string> Text { get; } = [];

    public Task<string> ReadTextAsync(string url, CancellationToken ct) => Down ? throw new HttpRequestException("sem rede") : Task.FromResult(Text.GetValueOrDefault(url) ??
        "Um laboratório europeu mostrou um robô que dobra toalhas em menos de um minuto. A máquina aprendeu com vídeos de pessoas em cozinhas reais. " +
        "Os tecidos mudam de forma a cada toque, o que baralha as câmaras. Os investigadores dizem que as camisas continuam a ser mais difíceis. " +
        "O equipamento ainda custa mais do que uma máquina de lavar industrial. A equipa espera testar o sistema em lares no próximo ano. " +
        "Cada falha fica gravada para treinar a versão seguinte. O código do projeto foi publicado para outros laboratórios usarem.");

    public Task<IReadOnlyList<FeedItem>> ReadAsync(string url, CancellationToken ct) => Task.FromResult<IReadOnlyList<FeedItem>>(Feed);
}

public class FakePublisher : IVideoPublisher
{
    public List<PublishRequest> Sent { get; } = [];
    public Task<PublishResult> PublishAsync(PlatformAccount account, PublishRequest request, CancellationToken ct)
    {
        Sent.Add(request);
        return Task.FromResult(new PublishResult("yt" + Sent.Count, "https://youtube.example/" + Sent.Count));
    }
    public Task<IReadOnlyList<DailyMetric>> ReadMetricsAsync(PlatformAccount account, string externalId, DateOnly from, DateOnly to, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DailyMetric>>([new(to, 100, 250, 41.5, 3)]);
}

public class PipelineTests
{
    [Fact]
    public async Task A_configuracao_inicial_tem_19_canais_um_por_nicho()
    {
        await using var world = await World.CreateAsync();
        await world.Use<AppDb>(async db =>
        {
            Assert.Equal(19, await db.Niches.CountAsync());
            Assert.Equal(19, await db.Channels.Select(c => c.NicheId).Distinct().CountAsync());
            Assert.Equal(16, await db.Characters.CountAsync());
            Assert.Equal(8, await db.Brands.CountAsync());
        });
        await world.Services.GetRequiredService<Migrator>().RunAsync();
        await world.Use<Seeder>(s => s.RunAsync());
        await world.Use<AppDb>(async db => Assert.Equal(19, await db.Channels.CountAsync()));
    }

    [Fact]
    public async Task Um_episodio_percorre_todas_as_etapas_com_duas_aprovacoes()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        Assert.Equal(ApprovalKind.Script, (await world.PendingAsync(episode.Id)).Kind);

        await world.Use<ApprovalService>(async a => await a.ApproveScriptAsync((await world.PendingAsync(episode.Id)).Id, World.Note, "eu", default));
        await world.RunAsync(episode.Id);
        var production = await world.LastStepAsync(episode.Id);
        Assert.Equal((StepType.Production, StepStatus.Running), (production.Type, production.Status));
        await world.Use<AppDb>(async db => Assert.True(await db.Outbox.AnyAsync(o => o.RoutingKey == ProductionStep.JobKey)));

        await world.RenderAsync(episode.Id);
        await world.RunAsync(episode.Id);
        await world.Use<ApprovalService>(async a => await a.ApproveVideoAsync((await world.PendingAsync(episode.Id)).Id, false, false, "eu", default));
        await world.RunAsync(episode.Id);
        await world.Use<AppDb>(async db =>
        {
            Assert.Equal(WorkflowStatus.Completed, await db.Workflows.Where(w => w.EpisodeId == episode.Id).Select(w => w.Status).FirstAsync());
            Assert.Equal(PublishingStatus.Simulated, (await db.PublishingJobs.FirstAsync()).Status);
            Assert.Equal(12, await db.Steps.CountAsync(s => s.Status == StepStatus.Completed));
        });
        Assert.Empty(world.Publisher.Sent);
    }

    [Fact]
    public async Task Sem_perspetiva_do_autor_o_guiao_nao_e_aprovado()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        var approval = await world.PendingAsync(episode.Id);
        await Assert.ThrowsAsync<DomainException>(() => world.Use<ApprovalService>(a => a.ApproveScriptAsync(approval.Id, "ok", "eu", default)));
        Assert.Equal(StepStatus.AwaitingApproval, (await world.LastStepAsync(episode.Id)).Status);
    }

    [Fact]
    public async Task Pedir_correcao_cria_outra_versao_e_guarda_o_comentario()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        await world.Use<ApprovalService>(async a => await a.RejectAsync((await world.PendingAsync(episode.Id)).Id, StepType.Script, "Abre com uma pergunta", "eu", default));
        await world.RunAsync(episode.Id);
        await world.Use<AppDb>(async db =>
        {
            Assert.Equal(2, await db.Scripts.CountAsync(s => s.EpisodeId == episode.Id));
            Assert.Equal("Abre com uma pergunta", (await db.Steps.FirstAsync(s => s.Type == StepType.Script && s.Revision == 2)).Feedback);
            Assert.Equal(1, await db.Steps.CountAsync(s => s.Type == StepType.Research));
        });
        Assert.Equal(ApprovalKind.Script, (await world.PendingAsync(episode.Id)).Kind);
    }

    [Fact]
    public async Task Duas_decisoes_ao_mesmo_tempo_so_contam_uma()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        var id = (await world.PendingAsync(episode.Id)).Id;
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            try { await world.Use<ApprovalService>(a => i % 2 == 0 ? a.ApproveScriptAsync(id, World.Note, "eu", default) : a.RejectAsync(id, StepType.Script, "não", "tu", default)); return true; }
            catch (DomainException) { return false; }
        }));
        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public async Task Mensagens_repetidas_executam_a_etapa_uma_vez()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        var step = await world.LastStepAsync(episode.Id);
        var worked = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => world.Get<StepProcessor, bool>(p => p.ProcessAsync(step.Id, default))));
        Assert.Equal(1, worked.Count(w => w));
        await world.Use<AppDb>(async db => Assert.Equal(1, await db.AgentExecutions.CountAsync(a => a.AgentKey == "research")));
    }

    [Fact]
    public async Task Um_worker_que_morre_e_substituido_sem_repetir_o_que_estava_feito()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        await world.Use<StepProcessor>(async p => await p.ProcessAsync((await world.LastStepAsync(episode.Id)).Id, default));
        var second = await world.LastStepAsync(episode.Id);
        var dead = await world.Get<WorkflowEngine, StepExecution?>(e => e.ClaimAsync(second.Id, TimeSpan.FromMinutes(15), default));
        Assert.Equal(0, await world.Get<WorkflowEngine, int>(e => e.RecoverAsync(default)));

        world.Time.Offset = TimeSpan.FromMinutes(16);
        Assert.Equal(1, await world.Get<WorkflowEngine, int>(e => e.RecoverAsync(default)));
        await world.RunAsync(episode.Id);
        Assert.False(await world.Get<WorkflowEngine, bool>(e => e.CompleteAsync(second.Id, dead!.LeaseToken!.Value, null)));
        await world.Use<AppDb>(async db => Assert.Equal(1, await db.Steps.CountAsync(s => s.Type == StepType.Research)));
        Assert.Equal(ApprovalKind.Script, (await world.PendingAsync(episode.Id)).Kind);
    }

    [Fact]
    public async Task Fontes_em_baixo_dao_nova_tentativa_e_depois_param()
    {
        await using var world = await World.CreateAsync();
        world.Pages.Down = true;
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        Assert.Equal(StepStatus.RetryPending, (await world.LastStepAsync(episode.Id)).Status);
        for (var i = 1; i < WorkflowEngine.MaxAttempts; i++)
        {
            world.Time.Offset += TimeSpan.FromHours(1);
            await world.Use<WorkflowEngine>(e => e.RecoverAsync(default));
            await world.RunAsync(episode.Id);
        }
        Assert.Equal(StepStatus.Failed, (await world.LastStepAsync(episode.Id)).Status);
        world.Pages.Down = false;
        await world.Use<WorkflowEngine>(async e => await e.RetryAsync((await world.LastStepAsync(episode.Id)).Id, default));
        await world.RunAsync(episode.Id);
        Assert.Equal(ApprovalKind.Script, (await world.PendingAsync(episode.Id)).Kind);
    }

    [Fact]
    public async Task O_orcamento_trava_antes_de_gastar()
    {
        await using var world = await World.CreateAsync();
        await world.Use<AppDb>(async db =>
        {
            await db.AiModels.ExecuteUpdateAsync(u => u.SetProperty(m => m.OutputPricePerMillion, 5000m));
            await db.Programs.ExecuteUpdateAsync(u => u.SetProperty(p => p.EpisodeBudget, 0.01m));
        });
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        var step = await world.LastStepAsync(episode.Id);
        Assert.Equal(StepStatus.Failed, step.Status);
        Assert.Contains("orçamento do episódio", step.Error);
        await world.Use<AppDb>(async db => Assert.Equal(0, await db.Costs.CountAsync()));
    }

    [Fact]
    public async Task Um_video_falhado_volta_a_tentar_e_um_resultado_antigo_e_ignorado()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        await world.Use<ApprovalService>(async a => await a.ApproveScriptAsync((await world.PendingAsync(episode.Id)).Id, World.Note, "eu", default));
        await world.RunAsync(episode.Id);
        var old = await world.LastStepAsync(episode.Id);
        await world.RenderAsync(episode.Id, ok: false);
        Assert.Equal(StepStatus.RetryPending, (await world.LastStepAsync(episode.Id)).Status);
        await world.Use<RenderResultService>(r => r.HandleAsync(new(old.Id, old.LeaseToken!.Value, true, "", [], null, 1, []), default));
        Assert.Equal(StepStatus.RetryPending, (await world.LastStepAsync(episode.Id)).Status);
    }

    [Fact]
    public async Task Um_episodio_simulado_nunca_e_publicado_a_serio()
    {
        await using var world = await World.CreateAsync("YouTube");
        var episode = await world.NewEpisodeAsync();
        await world.ToVideoApprovalAsync(episode.Id);
        await world.Use<ApprovalService>(async a => await a.ApproveVideoAsync((await world.PendingAsync(episode.Id)).Id, false, false, "eu", default));
        await world.RunAsync(episode.Id);
        Assert.Contains("simulado", (await world.LastStepAsync(episode.Id)).Error);
        Assert.Empty(world.Publisher.Sent);
    }

    [Fact]
    public async Task A_publicacao_usa_a_conta_do_canal_e_nao_repete()
    {
        await using var world = await World.CreateAsync("YouTube");
        var episode = await world.NewEpisodeAsync();
        await world.ToVideoApprovalAsync(episode.Id);
        await world.Use<ApprovalService>(async a => await a.ApproveVideoAsync((await world.PendingAsync(episode.Id)).Id, true, false, "eu", default));
        await world.Use<AppDb>(async db =>
        {
            await db.Episodes.ExecuteUpdateAsync(u => u.SetProperty(e => e.UsedSimulation, false).SetProperty(e => e.PublishAt, DateTimeOffset.UtcNow.AddDays(-1)));
            db.PlatformAccounts.Add(new PlatformAccount { ChannelId = episode.ChannelId, ExternalChannelId = "UC1", ProtectedRefreshToken = "x" });
            await db.SaveChangesAsync();
        });
        await world.RunAsync(episode.Id);
        var sent = Assert.Single(world.Publisher.Sent);
        Assert.True(sent.ContainsSyntheticMedia);
        Assert.True(sent.PublishAt > DateTimeOffset.UtcNow, "Uma hora perdida passa para o espaço seguinte.");
        await world.Use<AppDb>(async db => Assert.Equal(PublishingStatus.Scheduled, (await db.PublishingJobs.FirstAsync()).Status));

        await world.Use<AppDb>(async db =>
        {
            await db.Steps.Where(s => s.Type == StepType.Publish).ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, StepStatus.Pending));
            await db.Workflows.ExecuteUpdateAsync(u => u.SetProperty(w => w.Status, WorkflowStatus.Running));
        });
        await world.RunAsync(episode.Id);
        Assert.Single(world.Publisher.Sent);

        world.Time.Offset = TimeSpan.FromDays(9);
        Assert.Equal(1, await world.Get<AnalyticsService, int>(a => a.CollectAsync(default)));
        await world.Use<AppDb>(async db => Assert.Equal(PublishingStatus.Published, (await db.PublishingJobs.FirstAsync()).Status));
    }

    [Fact]
    public async Task Um_canal_infantil_exige_a_marca_de_conteudo_para_criancas()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync("FunVerse Kids", "Como os animais dormem no inverno frio");
        await world.ToVideoApprovalAsync(episode.Id);
        var approval = await world.PendingAsync(episode.Id);
        await Assert.ThrowsAsync<DomainException>(() => world.Use<ApprovalService>(a => a.ApproveVideoAsync(approval.Id, false, false, "eu", default)));
        await world.Use<ApprovalService>(a => a.ApproveVideoAsync(approval.Id, false, true, "eu", default));
    }

    [Fact]
    public async Task Dois_programas_produzem_em_paralelo_sem_se_misturarem()
    {
        await using var world = await World.CreateAsync();
        world.Pages.Text["https://exemplo.org/carros"] = "Uma marca apresentou um motor pequeno que gasta metade do combustível habitual. O carro chega às estradas europeias durante a primavera. " +
            "Os condutores de teste elogiaram o silêncio dentro da cabine. A caixa de velocidades foi desenhada de raiz para cidades. O preço final só será conhecido em março. A garantia cobre oito anos de utilização normal.";
        var robots = await world.NewEpisodeAsync();
        var cars = await world.NewEpisodeAsync("AutoVerse", "Novo motor pequeno gasta metade do combustível", "https://exemplo.org/carros");
        await Task.WhenAll(world.ToVideoApprovalAsync(robots.Id), world.ToVideoApprovalAsync(cars.Id));
        await world.Use<AppDb>(async db =>
        {
            var first = await db.Scripts.AsNoTracking().FirstAsync(s => s.EpisodeId == robots.Id);
            var second = await db.Scripts.AsNoTracking().FirstAsync(s => s.EpisodeId == cars.Id);
            Assert.Equal(["Nova", "Tomo"], first.Lines.Select(l => l.Speaker).Distinct().Order());
            Assert.Equal(["Faísca", "Pistão"], second.Lines.Select(l => l.Speaker).Distinct().Order());
            Assert.DoesNotContain("motor", first.PlainText);
            Assert.DoesNotContain("toalhas", second.PlainText);
            var plan = JsonSerializer.Deserialize<RenderPlan>((await db.Steps.FirstAsync(s => s.Type == StepType.Storyboard && s.Workflow!.EpisodeId == cars.Id)).Output, Json.Options)!;
            Assert.Equal("autoverse", plan.Theme);
        });
    }

    [Fact]
    public async Task A_base_de_dados_recusa_horarios_sobrepostos_mesmo_em_simultaneo()
    {
        await using var world = await World.CreateAsync();
        var (channel, program) = await world.Get<AppDb, (Guid, Guid)>(async db => { var x = await db.ChannelPrograms.FirstAsync(); await db.Slots.ExecuteDeleteAsync(); return (x.ChannelId, x.ProgramId); });
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            try { await world.Use<SchedulingService>(s => s.AddSlotAsync(channel, program, 2, new TimeOnly(18, i * 4), 30, default)); return true; }
            catch (Exception ex) when (ex is DomainException or DbUpdateException) { return false; }
        }));
        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public async Task A_grelha_escolhe_temas_e_nao_repete_o_mesmo_assunto()
    {
        await using var world = await World.CreateAsync();
        var niche = await world.Get<AppDb, Guid>(async db =>
        {
            var n = await db.Niches.FirstAsync(x => x.Name == "Robótica");
            n.FeedUrls = ["https://fonte.example/rss"];
            await db.SaveChangesAsync();
            return n.Id;
        });
        world.Pages.Feed.AddRange([new("Robô humanoide trabalha numa fábrica portuguesa", "https://a.example/1", "", DateTimeOffset.UtcNow), new("Drone robot entrega medicamentos nas ilhas", "https://b.example/1", "", DateTimeOffset.UtcNow)]);
        Assert.Equal(2, await world.Get<TrendService, int>(t => t.DiscoverAsync(niche, default)));
        Assert.Equal(0, await world.Get<TrendService, int>(t => t.DiscoverAsync(niche, default)));
        var created = 0;
        for (var day = 0; day < 9; day++)
        {
            created += await world.Get<SlotPlanner, int>(p => p.PlanAsync(default));
            world.Time.Offset += TimeSpan.FromDays(1);
        }
        await world.Use<AppDb>(async db => Assert.Equal(created, await db.Episodes.Select(e => new { e.ChannelId, e.PublishAt }).Distinct().CountAsync()));
        Assert.InRange(created, 1, 2);
    }

    [Fact]
    public async Task Cancelar_para_tudo()
    {
        await using var world = await World.CreateAsync();
        var episode = await world.NewEpisodeAsync();
        await world.RunAsync(episode.Id);
        await world.Use<WorkflowEngine>(e => e.CancelAsync(episode.Id, default));
        await world.RunAsync(episode.Id);
        await world.Use<AppDb>(async db =>
        {
            Assert.Equal(EpisodeStatus.Cancelled, (await db.Episodes.FirstAsync()).Status);
            Assert.False(await db.Approvals.AnyAsync(a => a.Status == ApprovalStatus.Pending));
        });
    }

    private static async Task<Episode> QuickAsync(World world, string note = "")
    {
        var channel = await world.Get<AppDb, Guid>(db => db.Channels.Where(c => c.Name == "FutureVerse Robôs").Select(c => c.Id).FirstAsync());
        return await world.Get<QuickVideoService, Episode>(q => q.CreateAsync(channel, note, default));
    }

    private static async Task<World> WithNewsAsync(string mode = "Simulado")
    {
        var world = await World.CreateAsync(mode);
        await world.Use<AppDb>(db => new AutoSetup(db, new ConfigurationBuilder().Build(), NullLogger<AutoSetup>.Instance).RunAsync());
        var now = DateTimeOffset.UtcNow;
        world.Pages.Feed.AddRange([
            new("10 best robot deals this week robotics drone", "https://a.org/lista", "robot robotics drone", now),
            new("Robot drone behind a paywall in robotics", "https://a.org/fechado", "robot robotics drone", now),
            new("New robot learns to fold towels at home", "https://a.org/toalhas", "robot", now)]);
        world.Pages.Text["https://a.org/fechado"] = "Assina para continuar a ler este artigo sobre robôs.";
        world.Pages.Text["https://a.org/toalhas"] = await world.Pages.ReadTextAsync("x", default) + " As mãos do robô têm sensores de pressão que avisam quando o tecido escorrega. A equipa compara o trabalho com o de uma criança a aprender a vestir-se sozinha pela primeira vez. Os testes seguintes vão usar lençóis e roupa molhada, que pesam mais e colam aos dedos da máquina.";
        return world;
    }

    [Fact]
    public async Task Com_um_clique_escolhe_a_tendencia_e_so_para_na_aprovacao_do_video()
    {
        await using var world = await WithNewsAsync();
        var episode = await QuickAsync(world, "Acho que isto muda as tarefas de casa.");
        Assert.Equal("New robot learns to fold towels at home", episode.Title);
        Assert.Equal("Acho que isto muda as tarefas de casa.", episode.AuthorNote);
        await world.RunAsync(episode.Id);
        Assert.Equal(StepType.Production, (await world.LastStepAsync(episode.Id)).Type);
        await world.RenderAsync(episode.Id);
        await world.RunAsync(episode.Id);
        Assert.Equal(ApprovalKind.Video, (await world.PendingAsync(episode.Id)).Kind);
        await Assert.ThrowsAsync<DomainException>(() => QuickAsync(world));
    }

    [Fact]
    public async Task Pedir_correcao_a_um_video_automatico_refaz_o_guiao_sem_parar()
    {
        await using var world = await WithNewsAsync();
        var episode = await QuickAsync(world);
        await world.RunAsync(episode.Id);
        await world.RenderAsync(episode.Id);
        await world.RunAsync(episode.Id);
        await world.Use<ApprovalService>(async a => await a.RejectAsync((await world.PendingAsync(episode.Id)).Id, StepType.Script, "Mais curto", "eu", default));
        await world.RunAsync(episode.Id);
        Assert.Equal((StepType.Production, 2), (await world.LastStepAsync(episode.Id) is var s ? (s.Type, s.Revision) : default));
        await world.Use<AppDb>(async db => Assert.Equal(2, (await db.Scripts.SingleAsync(x => x.EpisodeId == episode.Id && x.IsApproved)).Number));
    }

    [Fact]
    public async Task Um_video_automatico_publicado_a_serio_fica_com_hora_e_nao_privado_para_sempre()
    {
        await using var world = await WithNewsAsync("YouTube");
        var episode = await QuickAsync(world);
        await world.RunAsync(episode.Id);
        await world.RenderAsync(episode.Id);
        await world.RunAsync(episode.Id);
        await world.Use<ApprovalService>(async a => await a.ApproveVideoAsync((await world.PendingAsync(episode.Id)).Id, false, false, "eu", default));
        await world.Use<AppDb>(async db =>
        {
            await db.Episodes.ExecuteUpdateAsync(u => u.SetProperty(e => e.UsedSimulation, false));
            db.PlatformAccounts.Add(new PlatformAccount { ChannelId = episode.ChannelId, ExternalChannelId = "UC1", ProtectedRefreshToken = "x" });
            await db.SaveChangesAsync();
        });
        await world.RunAsync(episode.Id);
        Assert.InRange(Assert.Single(world.Publisher.Sent).PublishAt!.Value, DateTimeOffset.UtcNow.AddMinutes(20), DateTimeOffset.UtcNow.AddMinutes(30));
    }

    [Fact]
    public async Task O_arranque_liga_o_gemini_e_respeita_as_escolhas_da_pessoa()
    {
        await using var world = await World.CreateAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AI:Gemini:ApiKey"] = "chave" }).Build();
        Task Setup() => world.Use<AppDb>(db => new AutoSetup(db, configuration, NullLogger<AutoSetup>.Instance).RunAsync());
        await Setup();
        await world.Use<AppDb>(async db =>
        {
            Assert.False(await db.Agents.AnyAsync(a => a.AiModel!.Provider == AiProviderKind.Simulated));
            Assert.True(await db.Agents.AllAsync(a => a.MaxOutputTokens >= 16000 && a.TimeoutSeconds >= 240));
            Assert.Equal(12, (await db.Niches.ToListAsync()).Count(n => n.FeedUrls.Count > 0));
            var niche = await db.Niches.FirstAsync(n => n.Name == "Robótica");
            niche.FeedUrls = [];
            await db.SaveChangesAsync();
        });
        await Setup();
        await world.Use<AppDb>(async db =>
        {
            Assert.Empty((await db.Niches.FirstAsync(n => n.Name == "Robótica")).FeedUrls);
            Assert.Equal(2, await db.AiModels.CountAsync(m => m.Provider == AiProviderKind.Gemini));
        });
    }

    private class Busy(int failures) : ITextModel
    {
        private readonly SimulatedModel inner = new();
        public int Calls { get; private set; }
        public AiProviderKind Provider => AiProviderKind.Simulated;
        public bool IsConfigured => true;
        public Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken ct) => ++Calls <= failures ? throw new RateLimitException("429") : inner.CompleteAsync(request, ct);
    }

    [Fact]
    public async Task Um_limite_de_pedidos_espera_e_nao_perde_a_etapa()
    {
        await using var world = await World.CreateAsync();
        AgentRunner.RateLimitWait = TimeSpan.FromMilliseconds(5);
        var episode = await world.NewEpisodeAsync();
        var busy = new Busy(3);
        await world.Use<AppDb>(async db =>
        {
            var runner = new AgentRunner(db, [busy], new CostService(db, world.Time));
            var output = await runner.RunAsync<ResearchOutput>(AgentKeys.Research, episode, new { Title = "Robôs", Summary = "", Documents = new[] { new { Url = "https://a.org", Title = "a", Text = await world.Pages.ReadTextAsync("x", default) } } });
            Assert.True(output.Claims.Count > 0);
        });
        Assert.Equal(4, busy.Calls);
        await world.Use<AppDb>(async db => await Assert.ThrowsAsync<RateLimitException>(() => new AgentRunner(db, [new Busy(99)], new CostService(db, world.Time)).RunAsync<ResearchOutput>(AgentKeys.Research, episode, new { Title = "Robôs" })));
    }

    [Theory]
    [InlineData("10 most popular robotics stories of 2026", true)]
    [InlineData("Robotics Summit 2027 call for speakers ends Dec. 30", true)]
    [InlineData("Video Friday: Happy Robot Holidays 2026!", true)]
    [InlineData("Humanoid Robots Take a Step Back From Legs", false)]
    [InlineData("BYD brings free driving tech to 3 million cars", false)]
    [InlineData("Rare 140,000-year-old bone reveals new secrets", false)]
    public void Listas_e_convites_nao_dao_video(string title, bool weak) => Assert.Equal(weak, QuickVideoService.IsWeak(title));

    /// <summary>Responde como o Gemini, mas falha nos modelos que o teste escolher.</summary>
    private class Flaky(Func<string, Exception?> fail) : ITextModel
    {
        private readonly SimulatedModel inner = new();
        public List<string> Asked { get; } = [];
        public AiProviderKind Provider => AiProviderKind.Gemini;
        public bool IsConfigured => true;
        public Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken ct)
        {
            Asked.Add(request.Model);
            return fail(request.Model) is { } error ? throw error : inner.CompleteAsync(request, ct);
        }
    }

    [Theory]
    [InlineData("sobrecarregado")]
    [InlineData("quota")]
    public async Task Quando_o_modelo_principal_falha_o_de_reserva_responde_e_o_seguinte_nem_insiste(string kind)
    {
        await using var world = await World.CreateAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AI:Gemini:ApiKey"] = "chave" }).Build();
        await world.Use<AppDb>(db => new AutoSetup(db, configuration, NullLogger<AutoSetup>.Instance).RunAsync());
        var episode = await world.NewEpisodeAsync();
        var model = new Flaky(name => name != AutoSetup.GeminiModel ? null : kind == "quota" ? new ModelUnavailableException("acabou") : new TransientException("503"));
        var data = new { Title = "Robôs", Summary = "", Documents = new[] { new { Url = "https://a.org", Title = "a", Text = await world.Pages.ReadTextAsync("x", default) } } };
        await world.Use<AppDb>(async db =>
        {
            var runner = new AgentRunner(db, [model], new CostService(db, world.Time));
            await runner.RunAsync<ResearchOutput>(AgentKeys.Research, episode, data);
            await runner.RunAsync<ResearchOutput>(AgentKeys.Research, episode, data);
        });
        Assert.Equal(new List<string> { AutoSetup.GeminiModel, AutoSetup.GeminiReserve, AutoSetup.GeminiReserve }, model.Asked);
        await world.Use<AppDb>(async db => Assert.False((await db.Episodes.FirstAsync(e => e.Id == episode.Id)).UsedSimulation));
    }

    [Fact]
    public async Task Um_video_de_um_clique_faz_poucos_pedidos_ao_modelo()
    {
        await using var world = await WithNewsAsync();
        var episode = await QuickAsync(world);
        await world.RunAsync(episode.Id);
        await world.Use<AppDb>(async db => Assert.Equal(6, await db.AgentExecutions.CountAsync(a => a.EpisodeId == episode.Id)));
    }

    [Fact]
    public void Um_campo_em_falta_volta_para_tras_com_o_motivo()
    {
        Assert.Null(AgentRunner.Parse<ResearchOutput>("{}").Value);
        Assert.Null(AgentRunner.Parse<ScriptOutput>("{\"title\":\"x\",\"lines\":[{\"speaker\":\"Nova\"}]}").Value);
        Assert.NotNull(AgentRunner.Parse<ResearchOutput>("{\"claims\":[{\"text\":\"a\"}]}").Value);
        Assert.NotNull(AgentRunner.Parse<FactCheckOutput>("{\"verdicts\":[{\"index\":\"0\",\"verdict\":\"Supported\"}]}").Value);
    }

    private class Canned(int status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)status) { Content = new StringContent(body) });
    }

    private static Task<ModelReply> AskGemini(int status, string body) =>
        new GeminiModel(new HttpClient(new Canned(status, body)), new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AI:Gemini:ApiKey"] = "chave" }).Build())
            .CompleteAsync(new("gemini-3.8-flash", "sistema", "pedido", 100, "research"), default);

    [Fact]
    public async Task Le_as_respostas_e_os_erros_do_gemini()
    {
        var reply = await AskGemini(200, """{"candidates":[{"content":{"parts":[{"text":"{\"a\":"},{"text":"1}"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":10,"candidatesTokenCount":5,"thoughtsTokenCount":20}}""");
        Assert.Equal(("{\"a\":1}", 10, 25), (reply.Text, reply.InputTokens, reply.OutputTokens));
        await Assert.ThrowsAsync<TransientException>(() => AskGemini(503, """{"error":{"code":503,"message":"This model is currently experiencing high demand.","status":"UNAVAILABLE"}}"""));
        await Assert.ThrowsAsync<RateLimitException>(() => AskGemini(429, """{"error":{"code":429,"status":"RESOURCE_EXHAUSTED"}}"""));
        await Assert.ThrowsAsync<ModelUnavailableException>(() => AskGemini(429, """{"error":{"code":429,"details":[{"quotaId":"GenerateRequestsPerDayPerProjectPerModel-FreeTier"}]}}"""));
        await Assert.ThrowsAsync<ModelUnavailableException>(() => AskGemini(404, "{}"));
        Assert.Contains("chave", (await Assert.ThrowsAsync<DomainException>(() => AskGemini(403, "{}"))).Message);
        Assert.Contains("limite de tokens", (await Assert.ThrowsAsync<DomainException>(() => AskGemini(200, """{"candidates":[{"content":{},"finishReason":"MAX_TOKENS"}]}"""))).Message);
        Assert.Contains("SAFETY", (await Assert.ThrowsAsync<DomainException>(() => AskGemini(200, """{"promptFeedback":{"blockReason":"SAFETY"}}"""))).Message);
    }
}
