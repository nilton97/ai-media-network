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
                connection = null;
                var candidate = await new ConnectionFactory { Uri = new Uri(uri), ClientProvidedName = AppDomain.CurrentDomain.FriendlyName }.CreateConnectionAsync(ct);
                try
                {
                    await using var setup = await candidate.CreateChannelAsync(cancellationToken: ct);
                    await DeclareAsync(setup, ct);
                }
                catch
                {
                    // Só se guarda a ligação com as filas todas criadas. Caso contrário, faltariam filas sem ninguém dar por isso.
                    await candidate.DisposeAsync();
                    throw;
                }
                connection = candidate;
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
            var arguments = new Dictionary<string, object?> { ["x-dead-letter-exchange"] = DeadExchange };
            // Um episódio pode demorar mais do que os 30 minutos que o RabbitMQ dá por omissão.
            if (queue == ProductionStep.JobKey)
            {
                arguments["x-queue-type"] = "quorum";
                arguments["x-consumer-timeout"] = 4 * 60 * 60 * 1000;
            }
            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, arguments: arguments, cancellationToken: ct);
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
