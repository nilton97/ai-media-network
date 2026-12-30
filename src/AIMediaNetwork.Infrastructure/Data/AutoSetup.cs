using AIMediaNetwork.Application.Agents;
using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AIMediaNetwork.Infrastructure.Data;

/// <summary>Deixa a aplicação pronta a usar no arranque: fontes sugeridas e modelo de IA. Nunca altera o que uma pessoa escolheu.</summary>
public class AutoSetup(AppDb db, IConfiguration configuration, ILogger<AutoSetup> logger)
{
    public const string GeminiModel = "gemini-3.8-flash";
    /// <summary>O raciocínio do Gemini conta para o limite de saída, por isso os limites iniciais seriam curtos.</summary>
    public const int GeminiOutputTokens = 16000;
    public const int GeminiTimeout = 240;
    public const string GeminiReserve = "gemini-3.5-flash-lite";
    private const string FeedsAction = "Preencheu as fontes sugeridas";

    // Só entram feeds que foram abertos e tinham artigos recentes.
    private static readonly Dictionary<string, string[]> Feeds = new()
    {
        ["Inteligência artificial"] = ["https://www.technologyreview.com/topic/artificial-intelligence/feed/"],
        ["Robótica"] = ["https://spectrum.ieee.org/feeds/topic/robotics.rss", "https://www.therobotreport.com/feed/", "https://techxplore.com/rss-feed/robotics-news/"],
        ["Ciência"] = ["https://www.sciencedaily.com/rss/top/science.xml"],
        ["Geografia e países"] = ["https://www.atlasobscura.com/feeds/latest"],
        ["Mistérios e enigmas"] = ["https://www.sciencedaily.com/rss/fossils_ruins/archaeology.xml", "https://www.atlasobscura.com/feeds/latest"],
        ["Automóveis"] = ["https://www.carscoops.com/feed/"],
        ["Carros elétricos"] = ["https://electrek.co/feed/"],
        ["Carros clássicos"] = ["https://silodrome.com/feed/"],
        ["Supercarros"] = ["https://www.thesupercarblog.com/feed/"],
        ["SUVs e 4x4"] = ["https://expeditionportal.com/feed/"],
        ["Comédia"] = ["https://rss.upi.com/news/odd_news.rss"],
        ["Educação infantil"] = ["https://www.snexplores.org/feed"]
    };

    public async Task RunAsync(CancellationToken ct = default)
    {
        await FillFeedsAsync(ct);
        await AddMissingAgentsAsync(ct);
        await UseGeminiAsync(ct);
    }

    private async Task FillFeedsAsync(CancellationToken ct)
    {
        // Uma só vez: quem esvaziar as fontes de um nicho não as volta a encontrar no arranque seguinte.
        if (await db.AuditLogs.AnyAsync(a => a.Action == FeedsAction, ct)) return;
        var filled = 0;
        foreach (var niche in (await db.Niches.ToListAsync(ct)).Where(n => n.FeedUrls.Count == 0 && Feeds.ContainsKey(n.Name)))
        {
            niche.FeedUrls = [.. Feeds[niche.Name]];
            filled++;
        }
        db.AuditLogs.Add(new AuditLog { Action = FeedsAction, Target = $"{filled} nichos" });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Uma versão nova pode trazer agentes que a base de dados já existente ainda não tem.</summary>
    private async Task AddMissingAgentsAsync(CancellationToken ct)
    {
        var known = await db.Agents.Select(a => a.Key).ToListAsync(ct);
        var reference = await db.Agents.AsNoTracking().FirstOrDefaultAsync(a => a.Key == AgentKeys.Scriptwriter, ct);
        if (reference is null) return;
        foreach (var (key, name, tokens, prompt) in Prompts.All.Where(p => !known.Contains(p.Key)))
        {
            var agent = new AgentDefinition { Key = key, Name = name, AiModelId = reference.AiModelId, MaxOutputTokens = tokens };
            agent.Prompts.Add(new PromptVersion { AgentId = agent.Id, Number = 1, SystemPrompt = prompt, IsActive = true });
            db.Agents.Add(agent);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Com uma chave do Gemini, nenhum agente precisa de continuar no modelo simulado.</summary>
    private async Task UseGeminiAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(configuration["AI:Gemini:ApiKey"])) return;
        var models = await db.AiModels.Where(m => m.Provider == AiProviderKind.Gemini).ToListAsync(ct);
        var main = models.FirstOrDefault(m => m.IsEnabled && m.Name != GeminiReserve) ?? models.FirstOrDefault(m => m.IsEnabled);
        if (main is null) db.AiModels.Add(main = new AiModel { Provider = AiProviderKind.Gemini, Name = GeminiModel, InputPricePerMillion = 1.5m, OutputPricePerMillion = 7.5m });
        // Cada modelo tem a sua quota gratuita. Este entra quando o principal está sobrecarregado ou esgotou o dia.
        if (models.All(m => m.Name != GeminiReserve))
            db.AiModels.Add(new AiModel { Provider = AiProviderKind.Gemini, Name = GeminiReserve, InputPricePerMillion = 0.3m, OutputPricePerMillion = 2.5m });

        var moved = 0;
        foreach (var agent in await db.Agents.Include(a => a.AiModel).ToListAsync(ct))
        {
            if (agent.AiModel!.Provider == AiProviderKind.Simulated)
            {
                agent.AiModelId = main.Id;
                moved++;
            }
            else if (agent.AiModel.Provider != AiProviderKind.Gemini) continue;
            agent.MaxOutputTokens = Math.Max(agent.MaxOutputTokens, GeminiOutputTokens);
            agent.TimeoutSeconds = Math.Max(agent.TimeoutSeconds, GeminiTimeout);
        }
        if (moved > 0) db.AuditLogs.Add(new AuditLog { Action = "Ligou os agentes ao Gemini", Target = main.Name });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Gemini pronto: {Model}, com {Reserve} de reserva", main.Name, GeminiReserve);
    }
}
