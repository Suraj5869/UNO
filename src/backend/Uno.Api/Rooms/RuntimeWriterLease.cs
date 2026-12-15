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

    // A contender holds the separate request lock until it acquires the writer.
    public static async Task<RuntimeWriterLease> AcquireForDeploymentAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        var connection = await source.OpenConnectionAsync(ct);
        try
        {
            if (!await connection.ExecuteScalarAsync<bool>(new CommandDefinition("select pg_try_advisory_lock(120604)", cancellationToken: ct)))
                throw new InvalidOperationException("Another deployment handover is in progress.");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(60));
            while (!await connection.ExecuteScalarAsync<bool>(new CommandDefinition("select pg_try_advisory_lock(120603)", cancellationToken: deadline.Token)))
                await Task.Delay(500, deadline.Token);
            await connection.ExecuteAsync(new CommandDefinition("select pg_advisory_unlock(120604)", cancellationToken: ct));
            return new RuntimeWriterLease(connection);
        }
        catch
        {
            // Explicitly clear any session locks before returning a pooled connection.
            try { if (connection.State == System.Data.ConnectionState.Open) await connection.ExecuteAsync("select pg_advisory_unlock_all()"); }
            finally { await connection.DisposeAsync(); }
            throw;
        }
    }

    // A drained owner may recover only when no candidate is requesting ownership.
    public static async Task<RuntimeWriterLease?> TryRecoverAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        var connection = await source.OpenConnectionAsync(ct);
        var retained = false;
        try
        {
            if (!await connection.ExecuteScalarAsync<bool>(new CommandDefinition("select pg_try_advisory_lock(120604)", cancellationToken: ct))) return null;
            if (!await connection.ExecuteScalarAsync<bool>(new CommandDefinition("select pg_try_advisory_lock(120603)", cancellationToken: ct))) return null;
            await connection.ExecuteAsync(new CommandDefinition("select pg_advisory_unlock(120604)", cancellationToken: ct));
            retained = true;
            return new RuntimeWriterLease(connection);
        }
        finally
        {
            if (!retained)
            {
                try { if (connection.State == System.Data.ConnectionState.Open) await connection.ExecuteAsync("select pg_advisory_unlock_all()"); }
                finally { await connection.DisposeAsync(); }
            }
        }
    }

    public async Task VerifyOwnershipAsync(CancellationToken ct)
    {
        if (!await Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists(select 1 from pg_locks where locktype='advisory' and pid=pg_backend_pid() and classid=0 and objid=120603 and objsubid=1 and mode='ExclusiveLock' and granted)", cancellationToken: ct)))
            throw new InvalidOperationException("Runtime writer advisory lock lost; use session-mode pooling.");
    }

    public async Task<bool> HandoverRequestedAsync(CancellationToken ct)
    {
        await VerifyOwnershipAsync(ct);
        if (!await Connection.ExecuteScalarAsync<bool>(new CommandDefinition("select pg_try_advisory_lock(120604)", cancellationToken: ct))) return true;
        await Connection.ExecuteAsync(new CommandDefinition("select pg_advisory_unlock(120604)", cancellationToken: ct));
        return false;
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
