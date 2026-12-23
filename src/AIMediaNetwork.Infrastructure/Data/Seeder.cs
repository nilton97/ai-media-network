using AIMediaNetwork.Application.Agents;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AIMediaNetwork.Infrastructure.Data;

/// <summary>Cria a configuração inicial: 8 marcas, 19 nichos, 19 canais e 16 personagens. Só corre com a base de dados vazia.</summary>
public class Seeder(AppDb db, IConfiguration configuration, ILogger<Seeder> logger)
{
    private record NicheSeed(int Wave, string Niche, string Channel, string Brand, string Rule, string Keywords, bool TwoSources = false, bool Kids = false, bool Sensitive = false);

    private static readonly NicheSeed[] Niches =
    [
        new(1, "Inteligência artificial", "FutureVerse IA", "FutureVerse", "Testes e limites, não só anúncios.", "ia,inteligencia artificial,ai,artificial intelligence,modelo,model,llm,chatbot"),
        new(1, "Robótica", "FutureVerse Robôs", "FutureVerse", "Demonstrações com fonte identificada.", "robo,robot,robotics,humanoide,humanoid,drone"),
        new(1, "Ciência", "FutureVerse Ciência", "FutureVerse", "Citar o estudo original. Sem conselhos de saúde.", "ciencia,science,estudo,study,nasa,espaco,space,descoberta,discovery"),
        new(1, "Geografia e países", "WorldVerse", "WorldVerse", "Fronteiras disputadas apresentadas como tal.", "pais,country,cidade,city,ilha,island,rio,river,mapa,map,geografia"),
        new(1, "Mistérios e enigmas", "MysteryVerse", "MysteryVerse", "Separar factos, hipóteses e lendas.", "misterio,mystery,enigma,arqueologia,archaeology,antigo,ancient"),
        new(1, "Automóveis", "AutoVerse", "AutoVerse", "Lançamentos e indústria. Os subtemas ficam nos outros canais.", "carro,car,automovel,suv,motor,engine"),
        new(2, "Carros elétricos", "AutoVerse Elétricos", "AutoVerse", "Autonomia e preços sempre com data.", "eletrico,electric,ev,bateria,battery,carregamento,charging"),
        new(2, "Carros clássicos", "AutoVerse Clássicos", "AutoVerse", "A história de um só modelo por episódio.", "classico,classic,vintage,restauro,restoration"),
        new(2, "Supercarros", "AutoVerse Super", "AutoVerse", "Modelos 3D genéricos, sem copiar design nem logótipos.", "supercar,supercarro,hypercar,v12,v8"),
        new(2, "SUVs e 4x4", "AutoVerse 4x4", "AutoVerse", "Comparações com critérios fixos.", "suv,4x4,off road,pickup"),
        new(2, "Futebol mundial", "SportsVerse Futebol", "SportsVerse", "Sem imagens de jogos.", "futebol,football,soccer,golo,goal,liga,league", true),
        new(2, "NBA", "SportsVerse NBA", "SportsVerse", "Sem imagens de jogos nem logótipos.", "nba,basketball,basquetebol,playoffs", true),
        new(2, "Comédia", "FunVerse", "FunVerse", "Sketches originais, sem imitar pessoas reais.", "humor,comedia,comedy,insolito,funny"),
        new(3, "Imobiliário", "WealthVerse Casas", "WealthVerse", "Informação de mercado, sem conselhos.", "casa,house,imobiliario,real estate,habitacao,housing", Sensitive: true),
        new(3, "Bolsa e investimentos", "WealthVerse Bolsa", "WealthVerse", "Explica e contextualiza. Nunca recomenda comprar ou vender.", "bolsa,stock,mercado,market,acoes,shares", Sensitive: true),
        new(3, "Bilionários", "CelebrityVerse Fortunas", "CelebrityVerse", "Valores com fonte e data.", "bilionario,billionaire,fortuna,fortune", true),
        new(3, "Luxo e celebridades", "CelebrityVerse Luxo", "CelebrityVerse", "Só factos públicos.", "luxo,luxury,celebridade,celebrity", true),
        new(3, "Fofocas internacionais", "CelebrityVerse", "CelebrityVerse", "Duas fontes independentes. Sem rumores.", "celebridade,celebrity,ator,actor,cantor,singer", true),
        new(3, "Educação infantil", "FunVerse Kids", "FunVerse", "Educativo, adequado à idade, sem confrontos.", "criancas,kids,aprender,learn,animais,animals", Kids: true)
    ];

    private static readonly Dictionary<string, (string Name, string Role, string Personality)[]> Cast = new()
    {
        ["FutureVerse"] = [("Nova", "Exploradora", "Curiosa e rápida. Faz as perguntas que o público faria."), ("Tomo", "Analista", "Calmo e seco. Explica com exemplos do dia a dia.")],
        ["WorldVerse"] = [("Lira", "Exploradora", "Entusiasmada por lugares e pessoas."), ("Bento", "Cartógrafo", "Rigoroso com mapas, nomes e distâncias.")],
        ["MysteryVerse"] = [("Íris", "Investigadora", "Segue pistas e pede provas."), ("Corvo", "Cético", "Desconfia de respostas fáceis e tem humor negro leve.")],
        ["AutoVerse"] = [("Faísca", "Piloto", "Fala do que se sente a conduzir."), ("Pistão", "Mecânico", "Explica como as coisas funcionam por dentro.")],
        ["SportsVerse"] = [("Ginga", "Adepta", "Vive o jogo com emoção, sem insultos."), ("Apito", "Árbitro", "Regras, números e contexto.")],
        ["FunVerse"] = [("Pipa", "Brincalhona", "Absurda e gentil."), ("Zebedeu", "Sério", "Leva tudo à letra.")],
        ["WealthVerse"] = [("Safira", "Repórter", "Pergunta de onde vêm os números."), ("Duarte", "Historiador", "Compara com o passado. Nunca dá conselhos.")],
        ["CelebrityVerse"] = [("Glória", "Apresentadora", "Elegante e irónica, sem maldade."), ("Flash", "Repórter", "Só repete o que está confirmado.")]
    };

    public async Task RunAsync(CancellationToken ct = default)
    {
        if (await db.Networks.AnyAsync(ct)) return;
        var network = new Network { Name = "AI Media Network" };
        db.Networks.Add(network);
        var simulated = new AiModel { Provider = AiProviderKind.Simulated, Name = "simulado" };
        db.AiModels.Add(simulated);

        foreach (var (brandName, cast) in Cast)
        {
            var brand = new Brand { NetworkId = network.Id, Name = brandName, Theme = brandName.ToLowerInvariant() };
            db.Brands.Add(brand);
            var characters = cast.Select((c, i) => new VirtualCharacter
            {
                NetworkId = network.Id, BrandId = brand.Id, Name = c.Name, Role = c.Role, Personality = c.Personality, Seat = i == 0 ? "A" : "B",
                Voice = i == 0 ? "pf_dora" : "pm_alex", VoiceLicense = "Kokoro-82M, Apache 2.0"
            }).ToList();
            db.Characters.AddRange(characters);
            foreach (var seed in Niches.Where(n => n.Brand == brandName))
            {
                var niche = new Niche
                {
                    NetworkId = network.Id, Name = seed.Niche, EditorialRule = seed.Rule, Keywords = [.. seed.Keywords.Split(',')], RequiresTwoSources = seed.TwoSources,
                    IsForKids = seed.Kids, IsSensitive = seed.Sensitive, LaunchWave = seed.Wave, Audience = seed.Kids ? "Crianças dos 6 aos 10 anos" : "Público geral de língua portuguesa"
                };
                var channel = new Channel { NetworkId = network.Id, BrandId = brand.Id, NicheId = niche.Id, Name = seed.Channel, IsActive = seed.Wave == 1 };
                var program = new TvProgram
                {
                    NetworkId = network.Id, Name = $"{seed.Channel}: Em Foco", Description = "Um tema, duas vozes, três minutos.",
                    Format = seed.Kids ? DebateFormat.Educational : seed.Niche == "Comédia" ? DebateFormat.Humorous : DebateFormat.Conversation
                };
                db.AddRange(niche, channel, program, new ChannelProgram { ChannelId = channel.Id, ProgramId = program.Id });
                db.ProgramCharacters.AddRange(characters.Select(c => new ProgramCharacter { ProgramId = program.Id, CharacterId = c.Id }));
                var index = Array.IndexOf(Niches, seed);
                db.Slots.Add(ProgramSlot.Create(channel.Id, program.Id, index % 7, new TimeOnly(17 + index % 4, 0), 30));
            }
        }

        foreach (var (key, name, tokens, prompt) in Prompts.All)
        {
            var agent = new AgentDefinition { Key = key, Name = name, AiModelId = simulated.Id, MaxOutputTokens = tokens };
            agent.Prompts.Add(new PromptVersion { AgentId = agent.Id, Number = 1, SystemPrompt = prompt, IsActive = true });
            db.Agents.Add(agent);
        }

        db.Workers.AddRange(
            new WorkerDefinition { Key = "trends", Name = "Trend Discovery", Cron = "0 5 * * *" },
            new WorkerDefinition { Key = "planner", Name = "Planeamento da grelha", Cron = "0 6 * * *" },
            new WorkerDefinition { Key = "analytics", Name = "Analytics", Cron = "0 23 * * *" },
            new WorkerDefinition { Key = "recovery", Name = "Recuperação de etapas", Cron = "* * * * *" },
            new WorkerDefinition { Key = "research", Name = "Research", MaxConcurrency = 2 },
            new WorkerDefinition { Key = "factcheck", Name = "Fact Checking", MaxConcurrency = 2 },
            new WorkerDefinition { Key = "editorialplan", Name = "Editorial Planning", MaxConcurrency = 2 },
            new WorkerDefinition { Key = "dialogue", Name = "Debate and Dialogue", MaxConcurrency = 2 },
            new WorkerDefinition { Key = "script", Name = "Scriptwriting", MaxConcurrency = 2 },
            new WorkerDefinition { Key = "scriptfactcheck", Name = "Revisão factual do guião", MaxConcurrency = 2 },
            new WorkerDefinition { Key = "scriptapproval", Name = "Pedido de aprovação do guião" },
            new WorkerDefinition { Key = "storyboard", Name = "Storyboard" },
            new WorkerDefinition { Key = "production", Name = "Video Production" },
            new WorkerDefinition { Key = "quality", Name = "Quality Control" },
            new WorkerDefinition { Key = "videoapproval", Name = "Pedido de aprovação do vídeo" },
            new WorkerDefinition { Key = "publish", Name = "Publishing" });

        var email = configuration["Admin:Email"];
        var password = configuration["Admin:Password"];
        if (string.IsNullOrWhiteSpace(email) || (password?.Length ?? 0) < 12)
            throw new InvalidOperationException("Define Admin:Email e Admin:Password (12 caracteres ou mais) antes do primeiro arranque.");
        db.Users.Add(new AppUser { Email = email.Trim().ToLowerInvariant(), PasswordHash = Passwords.Hash(password!), Role = Roles.Admin });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Configuração inicial criada: {Count} canais", Niches.Length);
    }
}
