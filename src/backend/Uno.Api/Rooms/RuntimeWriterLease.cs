using Dapper;
using Npgsql;

namespace Uno.Api.Rooms;

// The advisory lock is session-scoped: keep the same physical connection
// for every checkpoint write and explicitly unlock before returning it.
public sealed class RuntimeWriterLease : IAsyncDisposable
{
    private NpgsqlConnection? _connection;
    private RuntimeWriterLease(NpgsqlConnection connection) => _connection = connection;
    public NpgsqlConnection Connection => _connection ?? throw new ObjectDisposedException(nameof(RuntimeWriterLease));

    public static async Task<RuntimeWriterLease> AcquireAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        var connection = await source.OpenConnectionAsync(ct);
        try
        {
            if (!await connection.ExecuteScalarAsync<bool>(new CommandDefinition("select pg_try_advisory_lock(120603)", cancellationToken: ct)))
                throw new InvalidOperationException("Another runtime checkpoint writer is active.");
            return new RuntimeWriterLease(connection);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        var connection = Interlocked.Exchange(ref _connection, null);
        if (connection is null) return;
        try
        {
            if (connection.State == System.Data.ConnectionState.Open)
                await connection.ExecuteAsync("select pg_advisory_unlock(120603)");
        }
        finally { await connection.DisposeAsync(); }
    }
}
