using AIMediaNetwork.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AIMediaNetwork.Integrations;

public static class DependencyInjection
{
    public static IServiceCollection AddIntegrations(this IServiceCollection services)
    {
        services.AddHttpClient<IFeedReader, FeedReader>(Public).ConfigurePrimaryHttpMessageHandler(SafeHttp.Handler);
        services.AddHttpClient<IPageReader, PageReader>(Public).ConfigurePrimaryHttpMessageHandler(SafeHttp.Handler);
        services.AddHttpClient<YouTubeClient>(c => c.Timeout = TimeSpan.FromMinutes(10));
        services.AddTransient<IVideoPublisher>(sp => sp.GetRequiredService<YouTubeClient>());
        return services;

        static void Public(HttpClient c)
        {
            c.Timeout = TimeSpan.FromSeconds(20);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("AIMediaNetwork/1.0");
        }
    }
}
