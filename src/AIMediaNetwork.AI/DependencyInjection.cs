using AIMediaNetwork.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AIMediaNetwork.AI;

public static class DependencyInjection
{
    public static IServiceCollection AddAi(this IServiceCollection services)
    {
        services.AddSingleton<ITextModel, SimulatedModel>();
        services.AddHttpClient<OpenAiModel>(Timeout);
        services.AddHttpClient<XaiModel>(Timeout);
        services.AddHttpClient<AnthropicModel>(Timeout);
        services.AddHttpClient<GeminiModel>(Timeout);
        services.AddTransient<ITextModel>(sp => sp.GetRequiredService<OpenAiModel>());
        services.AddTransient<ITextModel>(sp => sp.GetRequiredService<XaiModel>());
        services.AddTransient<ITextModel>(sp => sp.GetRequiredService<AnthropicModel>());
        services.AddTransient<ITextModel>(sp => sp.GetRequiredService<GeminiModel>());
        return services;

        // O limite real é o do agente. Este só evita ligações presas.
        static void Timeout(HttpClient c) => c.Timeout = TimeSpan.FromMinutes(5);
    }
}
