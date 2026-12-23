using Microsoft.Extensions.Logging;
using Npgsql;

namespace AIMediaNetwork.Infrastructure.Data;

/// <summary>
/// Aplica os ficheiros SQL por ordem, uma só vez cada, sob um lock global.
/// Vários processos podem arrancar ao mesmo tempo sem se atropelarem.
/// </summary>
public class Migrator(NpgsqlDataSource source, ILogger<Migrator> logger)
{
    private const long LockKey = 7_401_551;

    public async Task RunAsync(CancellationToken ct = default)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await Execute(connection, $"select pg_advisory_lock({LockKey})", ct);
        try
        {
            await Execute(connection, "create table if not exists schema_migrations (name text primary key, applied_at timestamptz not null default now())", ct);
            var assembly = typeof(Migrator).Assembly;
            foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".sql")).Order())
            {
                var name = resource.Split(".Migrations.")[1];
                await using (var check = new NpgsqlCommand("select 1 from schema_migrations where name = $1", connection) { Parameters = { new() { Value = name } } })
                    if (await check.ExecuteScalarAsync(ct) is not null) continue;
                using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
                await using var transaction = await connection.BeginTransactionAsync(ct);
                await Execute(connection, await reader.ReadToEndAsync(ct), ct);
                await using (var insert = new NpgsqlCommand("insert into schema_migrations (name) values ($1)", connection) { Parameters = { new() { Value = name } } })
                    await insert.ExecuteNonQueryAsync(ct);
                await transaction.CommitAsync(ct);
                logger.LogInformation("Migração {Name} aplicada", name);
            }
        }
        finally { await Execute(connection, $"select pg_advisory_unlock({LockKey})", CancellationToken.None); }
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}
