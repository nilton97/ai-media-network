using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Infrastructure.Data;
using AIMediaNetwork.Infrastructure.Messaging;
using AIMediaNetwork.Infrastructure.Security;
using AIMediaNetwork.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AIMediaNetwork.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connection = configuration.GetConnectionString("Database") ?? throw new InvalidOperationException("Falta ConnectionStrings:Database.");
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connection).Build());
        services.AddDbContext<AppDb>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddScoped<IAppDb>(sp => sp.GetRequiredService<AppDb>());
        services.AddSingleton<Migrator>().AddScoped<Seeder>().AddScoped<AutoSetup>();
        services.AddSingleton<RabbitConnection>();
        services.AddSingleton<IObjectStorage, FileStorage>();
        services.AddSingleton<ISecretProtector, AesSecretProtector>();
        services.AddSingleton(configuration.GetSection("Publishing").Get<PublishingOptions>() ?? new PublishingOptions());
        return services;
    }
}
