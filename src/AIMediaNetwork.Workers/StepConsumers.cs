using System.Text.Json;
using AIMediaNetwork.Application;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Data;
using AIMediaNetwork.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace AIMediaNetwork.Workers;

/// <summary>Um consumidor por etapa. Liga, desliga e muda de concorrência conforme o que está no dashboard.</summary>
public class StepConsumers(IServiceScopeFactory scopes, RabbitConnection rabbit, IConfiguration configuration, ILogger<StepConsumers> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // "Workers:Roles" separa os papéis por processo. Vazio significa todos.
        var roles = (configuration["Workers:Roles"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await Task.WhenAll(Enum.GetValues<StepType>().Where(t => roles.Count == 0 || roles.Contains(t.ToString())).Select(t => RunAsync(t, ct)));
    }

    private async Task RunAsync(StepType type, CancellationToken ct)
    {
        IChannel? channel = null;
        var active = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var wanted = await WantedConcurrencyAsync(type, ct);
                if (channel is { IsOpen: false } || (channel is not null && wanted != active))
                {
                    await channel.DisposeAsync();
                    channel = null;
                }
                if (channel is null && wanted > 0)
                {
                    channel = await rabbit.OpenAsync(confirms: false, (ushort)wanted, ct);
                    await channel.BasicQosAsync(0, (ushort)wanted, false, ct);
                    var consumer = new AsyncEventingBasicConsumer(channel);
                    var current = channel;
                    consumer.ReceivedAsync += (_, delivery) => HandleAsync(type, current, delivery, ct);
                    await channel.BasicConsumeAsync(WorkflowEngine.RoutingKey(type), autoAck: false, consumer, ct);
                }
                active = wanted;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("O consumidor de {Step} vai voltar a ligar: {Reason}", type, ex.Message); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        if (channel is not null) await channel.DisposeAsync();
    }

    private async Task<int> WantedConcurrencyAsync(StepType type, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var key = type.ToString().ToLowerInvariant();
        var worker = await scope.ServiceProvider.GetRequiredService<AppDb>().Workers.AsNoTracking().FirstOrDefaultAsync(w => w.Key == key, ct);
        return worker is { IsEnabled: true } ? Math.Clamp(worker.MaxConcurrency, 1, 16) : 0;
    }

    private async Task HandleAsync(StepType type, IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        StepMessage? message;
        try { message = JsonSerializer.Deserialize<StepMessage>(delivery.Body.Span, Json.Options); }
        catch (JsonException) { message = null; }
        try
        {
            if (message is null || message.StepId == Guid.Empty)
            {
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, ct);
                return;
            }
            await using var scope = scopes.CreateAsyncScope();
            var worked = await scope.ServiceProvider.GetRequiredService<StepProcessor>().ProcessAsync(message.StepId, ct);
            if (worked)
            {
                var key = type.ToString().ToLowerInvariant();
                await scope.ServiceProvider.GetRequiredService<AppDb>().Workers.Where(w => w.Key == key).ExecuteUpdateAsync(u => u.SetProperty(w => w.LastRunAt, DateTimeOffset.UtcNow), ct);
            }
            await channel.BasicAckAsync(delivery.DeliveryTag, false, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* a mensagem volta à fila quando o canal fecha */ }
        catch (Exception ex)
        {
            logger.LogError(ex, "Falha a tratar a mensagem de {Step}", type);
            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (channel.IsOpen) await channel.BasicNackAsync(delivery.DeliveryTag, false, requeue: true, CancellationToken.None);
        }
    }
}
