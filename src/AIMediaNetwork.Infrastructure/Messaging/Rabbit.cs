using System.Text;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace AIMediaNetwork.Infrastructure.Messaging;

/// <summary>Uma ligação partilhada por processo, com recuperação automática.</summary>
public sealed class RabbitConnection(IConfiguration configuration) : IAsyncDisposable
{
    public const string Exchange = "amn";
    public const string DeadExchange = "amn.dead";
    public const string ResultsKey = "media.results";

    private readonly SemaphoreSlim gate = new(1, 1);
    private IConnection? connection;

    public static IEnumerable<string> Queues =>
        Enum.GetValues<StepType>().Select(WorkflowEngine.RoutingKey).Append(ProductionStep.JobKey).Append(ResultsKey);

    public async Task<IChannel> OpenAsync(bool confirms, ushort concurrency, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (connection is not { IsOpen: true })
            {
                if (connection is not null) await connection.DisposeAsync();
                var uri = configuration["Rabbit:Uri"] ?? throw new InvalidOperationException("Falta a configuração Rabbit:Uri.");
                connection = await new ConnectionFactory { Uri = new Uri(uri), ClientProvidedName = AppDomain.CurrentDomain.FriendlyName }.CreateConnectionAsync(ct);
                await using var setup = await connection.CreateChannelAsync(cancellationToken: ct);
                await DeclareAsync(setup, ct);
            }
            return await connection.CreateChannelAsync(new CreateChannelOptions(confirms, confirms, consumerDispatchConcurrency: concurrency), ct);
        }
        finally { gate.Release(); }
    }

    private static async Task DeclareAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(DeadExchange, ExchangeType.Fanout, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync("dead", durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync("dead", DeadExchange, "", cancellationToken: ct);
        foreach (var queue in Queues)
        {
            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?> { ["x-dead-letter-exchange"] = DeadExchange }, cancellationToken: ct);
            await channel.QueueBindAsync(queue, Exchange, queue, cancellationToken: ct);
        }
    }

    public static ReadOnlyMemory<byte> Body(string json) => Encoding.UTF8.GetBytes(json);

    public async ValueTask DisposeAsync()
    {
        if (connection is not null) await connection.DisposeAsync();
        gate.Dispose();
    }
}
