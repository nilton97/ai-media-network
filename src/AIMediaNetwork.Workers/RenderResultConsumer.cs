using System.Text.Json;
using AIMediaNetwork.Application;
using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Infrastructure.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace AIMediaNetwork.Workers;

/// <summary>Recebe os resultados do serviço Python de renderização.</summary>
public class RenderResultConsumer(IServiceScopeFactory scopes, RabbitConnection rabbit, ILogger<RenderResultConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        IChannel? channel = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (channel is not { IsOpen: true })
                {
                    channel = await rabbit.OpenAsync(confirms: false, 1, ct);
                    await channel.BasicQosAsync(0, 1, false, ct);
                    var consumer = new AsyncEventingBasicConsumer(channel);
                    var current = channel;
                    consumer.ReceivedAsync += (_, d) => HandleAsync(current, d, ct);
                    await channel.BasicConsumeAsync(RabbitConnection.ResultsKey, autoAck: false, consumer, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("A fila de resultados vai voltar a ligar: {Reason}", ex.Message); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        if (channel is not null) await channel.DisposeAsync();
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        try
        {
            var result = JsonSerializer.Deserialize<RenderResult>(delivery.Body.Span, Json.Options) ?? throw new JsonException("vazio");
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RenderResultService>().HandleAsync(result, ct);
            await channel.BasicAckAsync(delivery.DeliveryTag, false, ct);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Resultado de renderização ilegível");
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "Falha a gravar o resultado da renderização");
            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (channel.IsOpen) await channel.BasicNackAsync(delivery.DeliveryTag, false, requeue: true, CancellationToken.None);
        }
    }
}
