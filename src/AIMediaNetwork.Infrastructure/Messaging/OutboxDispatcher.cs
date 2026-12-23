using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace AIMediaNetwork.Infrastructure.Messaging;

/// <summary>Envia para o RabbitMQ o que ficou gravado na outbox. Entrega pelo menos uma vez; os workers toleram repetidos.</summary>
public class OutboxDispatcher(IServiceScopeFactory scopes, RabbitConnection rabbit, ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        IChannel? channel = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (channel is not { IsOpen: true }) channel = await rabbit.OpenAsync(confirms: true, 1, ct);
                if (await DispatchAsync(channel, ct) == 0) await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning("A outbox não conseguiu enviar: {Reason}", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        if (channel is not null) await channel.DisposeAsync();
    }

    private async Task<int> DispatchAsync(IChannel channel, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.Outbox.FromSqlRaw("select * from outbox where sent_at is null order by created_at limit 50 for update skip locked").ToListAsync(ct);
        foreach (var message in batch)
        {
            await channel.BasicPublishAsync(RabbitConnection.Exchange, message.RoutingKey, mandatory: true,
                new BasicProperties { Persistent = true, ContentType = "application/json", MessageId = message.Id.ToString() }, RabbitConnection.Body(message.Payload), ct);
            message.SentAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return batch.Count;
    }
}
