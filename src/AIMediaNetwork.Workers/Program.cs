using AIMediaNetwork.AI;
using AIMediaNetwork.Application;
using AIMediaNetwork.Infrastructure;
using AIMediaNetwork.Infrastructure.Data;
using AIMediaNetwork.Infrastructure.Messaging;
using AIMediaNetwork.Integrations;
using AIMediaNetwork.Workers;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddJsonConsole(o => o.IncludeScopes = true).AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning).AddFilter("System.Net.Http", LogLevel.Warning);
builder.Services.AddApplication().AddInfrastructure(builder.Configuration).AddAi().AddIntegrations();
builder.Services.AddHostedService<OutboxDispatcher>().AddHostedService<StepConsumers>().AddHostedService<RenderResultConsumer>().AddHostedService<SchedulerLoop>();
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

var host = builder.Build();
await host.Services.GetRequiredService<Migrator>().RunAsync();
await using (var scope = host.Services.CreateAsyncScope()) await scope.ServiceProvider.GetRequiredService<Seeder>().RunAsync();
await host.RunAsync();
