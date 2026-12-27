using System.Net;
using System.Text.Json;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Application.Agents;
using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Security;
using AIMediaNetwork.Integrations;
using Microsoft.Extensions.Configuration;

namespace AIMediaNetwork.UnitTests;

public class ScheduleTests
{
    private static readonly TimeZoneInfo Lisbon = TimeZoneInfo.FindSystemTimeZoneById("Europe/Lisbon");
    private static ProgramSlot Slot(int day, int hour, int minute = 0) => ProgramSlot.Create(Guid.NewGuid(), Guid.NewGuid(), day, new TimeOnly(hour, minute), 30);

    [Fact]
    public void A_hora_local_mantem_se_quando_a_hora_muda()
    {
        // Portugal passa de UTC+0 para UTC+1 a 29 de março de 2026.
        var slot = Slot(5, 18);
        var before = slot.NextOccurrence(new DateTimeOffset(2026, 3, 27, 0, 0, 0, TimeSpan.Zero), Lisbon);
        var after = slot.NextOccurrence(before, Lisbon);
        Assert.Equal(18, before.UtcDateTime.Hour);
        Assert.Equal(17, after.UtcDateTime.Hour);
    }

    [Fact]
    public void Uma_hora_que_nao_existe_avanca()
    {
        var at = Slot(6, 1, 30).NextOccurrence(new DateTimeOffset(2026, 3, 28, 12, 0, 0, TimeSpan.Zero), Lisbon);
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 1, 30, 0, TimeSpan.Zero), at);
    }

    [Fact]
    public void A_proxima_ocorrencia_e_sempre_no_futuro()
    {
        var slot = Slot(2, 9);
        var now = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddDays(7), slot.NextOccurrence(now, Lisbon));
    }

    [Fact]
    public void Recusa_um_espaco_que_passa_da_semana() => Assert.Throws<DomainException>(() => ProgramSlot.Create(Guid.NewGuid(), Guid.NewGuid(), 6, new TimeOnly(23, 50), 30));

    [Fact]
    public void O_cron_usa_a_hora_da_rede() =>
        Assert.Equal(new DateTimeOffset(2026, 7, 1, 4, 0, 0, TimeSpan.Zero), SchedulingService.NextRun("0 5 * * *", "Europe/Lisbon", new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero)));
}

public class EditorialTests
{
    private static Claim Person(params string[] urls) => new() { Text = "x", IsAboutPerson = true, Evidence = urls.Select(u => new Evidence(u, "x")).ToList() };
    private static readonly FactVerdict Yes = new(0, "Supported", "");

    [Fact]
    public void Afirmacao_sem_fonte_nunca_passa() => Assert.Equal(ClaimVerdict.Insufficient, FactCheckStep.Judge(Person(), Yes, false).Item1);

    [Fact]
    public void Dois_enderecos_do_mesmo_site_contam_como_uma_fonte() =>
        Assert.Equal(ClaimVerdict.Insufficient, FactCheckStep.Judge(Person("https://www.site.com/a", "https://news.site.com/b"), Yes, true).Item1);

    [Fact]
    public void Duas_fontes_independentes_chegam() => Assert.Equal(ClaimVerdict.Supported, FactCheckStep.Judge(Person("https://a.com/1", "https://b.com/1"), Yes, true).Item1);

    [Fact]
    public void Veredicto_desconhecido_nao_conta_como_confirmado() =>
        Assert.Equal(ClaimVerdict.Unverified, FactCheckStep.Judge(Person("https://a.com/1"), new(0, "talvez", ""), false).Item1);

    [Fact]
    public void O_debate_recusa_falas_longas_repetidas_ou_com_provas_inventadas()
    {
        var previous = new List<DialogueTurn> { new("Nova", 1, "Os robôs dobram toalhas cada vez melhor", []) };
        Assert.NotNull(DialogueStep.Validate(new(string.Join(' ', Enumerable.Repeat("palavra", 61)), []), [], 1));
        Assert.NotNull(DialogueStep.Validate(new("Os robôs dobram toalhas cada vez melhor!", []), previous, 1));
        Assert.NotNull(DialogueStep.Validate(new("Isto é novo", [3]), previous, 1));
        Assert.Null(DialogueStep.Validate(new("Mas ninguém explica o preço dessas máquinas", [0]), previous, 1));
    }

    [Fact]
    public void Conteudo_infantil_e_sempre_educativo() => Assert.Equal(DebateFormat.Educational, DialogueStep.AllowedFormat(DebateFormat.IntenseDebate, true));

    [Fact]
    public void Numeros_sem_apoio_geram_aviso()
    {
        var script = new ScriptVersion { Title = "t", Lines = [new("Nova", "Foram 40 robôs e 12 pessoas.", [], Visual.Studio)] };
        var issue = Assert.Single(ScriptFactCheckStep.UnsupportedNumbers(script, [new Claim { Text = "Estiveram 12 pessoas." }]));
        Assert.Contains("40", issue.Problem);
    }

    [Fact]
    public void O_storyboard_limita_as_cenas_de_IA_a_um_quinto()
    {
        var generative = new Visual(VisualKind.Generative, Prompt: "a robot arm");
        var script = new ScriptVersion { Title = "t", Lines = Enumerable.Range(0, 10).Select(i => new ScriptLine(i % 2 == 0 ? "Nova" : "Tomo", "uma fala com exatamente seis palavras", [], generative)).ToList() };
        var cast = new[] { new VirtualCharacter { Name = "Nova", Seat = "A" }, new VirtualCharacter { Name = "Tomo", Seat = "B" } };
        var plan = StoryboardStep.Plan(new Episode { Title = "t" }, script, new Channel { Name = "c", Brand = new Brand { Name = "b" } }, cast);
        Assert.Equal(2, plan.Lines.Count(l => l.Visual == "Generative"));
    }

    [Fact]
    public void O_guiao_recusa_quem_nao_participa() => Assert.Throws<DomainException>(() =>
        ScriptStep.Build(Guid.NewGuid(), 1, new("t", "d", [], [new("Nova", "a", [], null), new("Intruso", "b", [], null)], null), [], ["Nova", "Tomo"]));

    [Fact]
    public void Tendencias_juntam_a_mesma_noticia_e_respeitam_temas_proibidos()
    {
        var now = DateTimeOffset.UtcNow;
        var niche = new Niche { Name = "IA", Keywords = ["robô"], ForbiddenTopics = ["guerra"] };
        var topics = TrendService.Rank(niche,
        [
            new("Novo robô dobra roupa em casa", "https://a.com/1", "", now), new("Robô novo dobra roupa em casa sozinho", "https://b.com/1", "", now.AddHours(-1)),
            new("Robô usado na guerra", "https://c.com/1", "", now), new("Receita de bolo", "https://d.com/1", "", now), new("Robô antigo", "https://e.com/1", "", now.AddDays(-30))
        ], now);
        var topic = Assert.Single(topics);
        Assert.Equal(2, topic.Sources.Count);
    }

    [Fact]
    public void Texto_reaproveitado_e_detetado()
    {
        const string text = "o robô aprendeu a dobrar toalhas depois de ver milhares de vídeos feitos por pessoas em casa";
        Assert.True(TextTools.ShingleSimilarity(text, "Hoje " + text) > 0.9);
        Assert.True(TextTools.ShingleSimilarity(text, "um carro elétrico bateu o recorde de autonomia numa estrada da Noruega") < 0.05);
    }

    [Fact]
    public void A_qualidade_bloqueia_sem_licenca_ou_sem_audio()
    {
        var script = new ScriptVersion { Title = "t", Lines = [new("Nova", string.Join(' ', Enumerable.Repeat("a", 50)), [], Visual.Studio)] };
        var video = new MediaAsset { Kind = "video", StoragePath = "v", Origin = "o", Probe = new(1920, 1080, 30, 25, false, -14, 1) };
        var failed = QualityStep.Evaluate([video], script).Where(c => !c.Passed && c.Blocking).Select(c => c.Rule).ToList();
        Assert.Equal(["Com áudio", "Origem e licença registadas"], failed);
    }
}

public class AgentTests
{
    [Fact]
    public void Le_JSON_dentro_de_texto() => Assert.Equal("a", AgentRunner.Parse<TurnOutput>("```json\n{\"text\":\"a\",\"claims\":[]}\n```").Value!.Text);

    [Fact]
    public void Explica_porque_o_JSON_nao_serve() => Assert.Equal("sem objeto JSON", AgentRunner.Parse<TurnOutput>("olá").Error);

    [Fact]
    public void Calcula_o_preco() => Assert.Equal(0.0135m, AgentRunner.Price(new AiModel { Name = "m", InputPricePerMillion = 3, OutputPricePerMillion = 15 }, 2000, 500));

    [Fact]
    public void As_repeticoes_esperam_cada_vez_mais_ate_um_limite()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), WorkflowEngine.Backoff(1));
        Assert.Equal(TimeSpan.FromSeconds(135), WorkflowEngine.Backoff(3));
        Assert.Equal(TimeSpan.FromMinutes(30), WorkflowEngine.Backoff(12));
    }
}

public class IntegrationRulesTests
{
    private static PublishRequest Request(DateTimeOffset? at) => new(Guid.NewGuid(), "v", null, "Título <1>", "d", ["ia"], "pt",
        new Dictionary<string, LocalizedText> { ["en"] = new("Title", "d") }, new Dictionary<string, string>(), at, true, false);

    [Fact]
    public void O_video_entra_sempre_privado_e_declarado()
    {
        var body = YouTubeClient.BuildVideo(Request(new DateTimeOffset(2027, 1, 2, 18, 0, 0, TimeSpan.Zero)), "amn1");
        var status = body["status"]!;
        Assert.Equal("private", status["privacyStatus"]!.GetValue<string>());
        Assert.True(status["containsSyntheticMedia"]!.GetValue<bool>());
        Assert.False(status["selfDeclaredMadeForKids"]!.GetValue<bool>());
        Assert.Equal("2027-01-02T18:00:00Z", status["publishAt"]!.GetValue<string>());
        Assert.DoesNotContain("<", body["snippet"]!["title"]!.GetValue<string>());
        Assert.Contains("amn1", body["snippet"]!["tags"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.Equal("Title", body["localizations"]!["en"]!["title"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("169.254.169.254")]
    [InlineData("192.168.1.1")]
    [InlineData("172.20.0.5")]
    [InlineData("100.64.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("fd00::1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2002:a00:1::")]
    public void Enderecos_internos_sao_recusados(string ip) => Assert.False(SafeHttp.IsPublic(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700::1111")]
    public void Enderecos_publicos_sao_aceites(string ip) => Assert.True(SafeHttp.IsPublic(IPAddress.Parse(ip)));

    [Fact]
    public void Le_RSS_e_Atom()
    {
        var rss = FeedReader.Parse("<rss><channel><item><title>A &amp; B</title><link>https://a.com/1</link><pubDate>Wed, 23 Dec 2026 10:00:00 GMT</pubDate><description>&lt;p&gt;Olá&lt;/p&gt;</description></item></channel></rss>");
        Assert.Equal(("A & B", "Olá", 10), (rss[0].Title, rss[0].Summary, rss[0].PublishedAt!.Value.Hour));
        var atom = FeedReader.Parse("<feed xmlns='http://www.w3.org/2005/Atom'><entry><title>T</title><link rel='self' href='https://x.com/s'/><link href='https://x.com/1'/><updated>2026-12-23T10:00:00Z</updated></entry></feed>");
        Assert.Equal("https://x.com/1", atom[0].Url);
    }

    [Fact]
    public void Um_feed_nao_consegue_ler_ficheiros_do_servidor()
    {
        var items = FeedReader.Parse("<!DOCTYPE r [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><rss><channel><item><title>ok</title><link>https://a.com</link></item></channel></rss>");
        Assert.Equal("ok", items[0].Title);
    }

    [Fact]
    public void Extrai_so_o_artigo()
    {
        var text = PageReader.Extract("<nav><p>menu menu menu menu menu menu menu menu menu menu</p></nav><article><p>Este é um parágrafo suficientemente longo para contar como texto.</p><script>x()</script></article>");
        Assert.Equal("Este é um parágrafo suficientemente longo para contar como texto.", text);
    }

    [Fact]
    public void Os_tokens_sao_cifrados_e_a_alteracao_e_detetada()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Security:EncryptionKey"] = Convert.ToBase64String(new byte[32]) }).Build();
        var protector = new AesSecretProtector(config);
        var secret = protector.Protect("token");
        Assert.DoesNotContain("token", secret);
        Assert.Equal("token", protector.Unprotect(secret));
        var bytes = Convert.FromBase64String(secret);
        bytes[^1] ^= 1;
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect(Convert.ToBase64String(bytes)));
    }

    [Fact]
    public void As_palavras_passe_verificam_se_sem_guardar_o_texto()
    {
        var hash = Passwords.Hash("uma-palavra-longa");
        Assert.True(Passwords.Verify("uma-palavra-longa", hash));
        Assert.False(Passwords.Verify("outra", hash));
    }
}
