using Dapper;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Uno.Api.Rooms;

// Single API instance only. Checkpoints are private server data.
public sealed class RuntimeRecoveryService(RoomStore rooms,IServiceProvider services,ILogger<RuntimeRecoveryService> logger, bool requireWriterLease = false) : BackgroundService
{
    private bool RequiresWriter => requireWriterLease || services.GetRequiredService<IHostEnvironment>().IsProduction();
    private RuntimeAdmission? Admission => services.GetService<RuntimeAdmission>();
    private bool _handedOver;
    private long _lastSuccess;
    private long _generation;
    private bool _checkpointEstablished;
    private bool _checkpointFault;
    private CheckpointAnchor? _anchor;
    private string? _anchorDigest;
    private long _nextSocialCleanup;
    private RuntimeWriterLease? _writerLease;
    public bool Healthy => (Admission?.Active ?? true) && !Volatile.Read(ref _checkpointFault) && Interlocked.Read(ref _lastSuccess) is var last && last != 0 &&
        Environment.TickCount64 - last < 15000;
    private NpgsqlDataSource? Source => services.GetService<NpgsqlDataSource>();
    private byte[] Key()
    {
        var value=services.GetRequiredService<IConfiguration>()["Security:CheckpointKey"];
        if(string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("Security:CheckpointKey is required for database recovery.");
        var key=Convert.FromBase64String(value);
        if(key.Length!=32) throw new InvalidOperationException("Checkpoint key must be 32 bytes.");
        return key;
    }
    private sealed record Envelope(int Version,string Nonce,string Ciphertext,string Tag,long Generation = 0);
    private string Encrypt(string json, long generation)
    {
        var nonce=RandomNumberGenerator.GetBytes(12);
        var plain=Encoding.UTF8.GetBytes(json);
        var cipher=new byte[plain.Length];
        var tag=new byte[16];
        using var aes=new AesGcm(Key(),16);
        aes.Encrypt(nonce,plain,cipher,tag,Encoding.UTF8.GetBytes($"uno-runtime-v2:{generation}"));
        return JsonSerializer.Serialize(new Envelope(2,Convert.ToBase64String(nonce),Convert.ToBase64String(cipher),Convert.ToBase64String(tag),generation));
    }
    private string Decrypt(string json, long generation)
    {
        var envelope=JsonSerializer.Deserialize<Envelope>(json) ?? throw new InvalidOperationException("Invalid checkpoint envelope");
        if (!((envelope.Version==1 && generation==0 && envelope.Generation==0) ||
              (envelope.Version==2 && generation>0 && envelope.Generation==generation)))
            throw new InvalidOperationException("Checkpoint generation mismatch.");
        var associatedData = envelope.Version==1 ? "uno-runtime-v1" : $"uno-runtime-v2:{generation}";
        var cipher=Convert.FromBase64String(envelope.Ciphertext);
        var plain=new byte[cipher.Length];
        using var aes=new AesGcm(Key(),16);
        aes.Decrypt(Convert.FromBase64String(envelope.Nonce),cipher,Convert.FromBase64String(envelope.Tag),plain,Encoding.UTF8.GetBytes(associatedData));
        return Encoding.UTF8.GetString(plain);
    }
    public override async Task StartAsync(CancellationToken ct)
    {
        try
        {
        if(Source is {} source)
        {
            _ = Key();
            await using var db=await source.OpenConnectionAsync(ct);
            if (services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>().IsProduction())
            {
                var safe = await db.ExecuteScalarAsync<bool>(new CommandDefinition("""
                    select pg_has_role(current_user,'uno_runtime','USAGE')
                    and not exists(select 1 from pg_roles r where (r.rolsuper or r.rolbypassrls or r.rolcreaterole or r.rolcreatedb) and pg_has_role(current_user,r.oid,'MEMBER'))
                    and not has_schema_privilege(current_user,'uno','CREATE')
                    and not has_table_privilege(current_user,'uno.runtime_checkpoint','DELETE,TRUNCATE')
                    and not has_table_privilege(current_user,'uno.cosmetic_items','INSERT,UPDATE,DELETE,TRUNCATE')
                    """, cancellationToken:ct));
                if (!safe) throw new InvalidOperationException("Unsafe effective database runtime privileges.");
            }
            await db.ExecuteAsync(new CommandDefinition("""
                select match_mode,bot_difficulty from uno.matches limit 0;
                select abandoned from uno.match_players limit 0;
                select required_level,required_season_xp from uno.cosmetic_items limit 0;
                select user_id,amount,idempotency_key from uno.xp_transactions limit 0;
                select room_code from uno.live_room_invitations limit 0;
                """,cancellationToken:ct));
            if (RequiresWriter)
            {
                _writerLease = await RuntimeWriterLease.AcquireForDeploymentAsync(source, ct);
            }
            await RestoreCheckpointAsync(_writerLease?.Connection ?? db, ct);
            Interlocked.Exchange(ref _lastSuccess, Environment.TickCount64);
        }
        Admission?.Activate();
        await base.StartAsync(ct);
        }
        catch
        {
            await ReleaseLease();
            throw;
        }
    }
    private async Task RestoreCheckpointAsync(NpgsqlConnection db, CancellationToken ct)
    {
            var row=await db.QuerySingleOrDefaultAsync<CheckpointRow>(new CommandDefinition("select state::text as Json,generation from uno.runtime_checkpoint where id=1",cancellationToken:ct));
            if(row is not null)
            {
                var plaintext=Decrypt(row.Json,row.Generation);
                var configuration=services.GetRequiredService<IConfiguration>();
                var anchorMode=configuration["Security:CheckpointAnchorMode"];
                var independentAnchor=string.Equals(anchorMode,"IndependentDatabase",StringComparison.OrdinalIgnoreCase);
                var anchorConnection=configuration["Security:AnchorConnectionString"];
                if (independentAnchor && string.IsNullOrWhiteSpace(anchorConnection))
                    throw new InvalidOperationException("Security:AnchorConnectionString is required for IndependentDatabase checkpoint mode.");
                if (independentAnchor || (!services.GetRequiredService<IHostEnvironment>().IsProduction() && !string.IsNullOrWhiteSpace(anchorConnection)))
                {
                    _anchor=new CheckpointAnchor(anchorConnection!);
                    await _anchor.ReconcileAsync(row.Generation,row.Json,ct);
                    _anchorDigest=CheckpointAnchor.Digest(row.Json);
                }
                else if (services.GetRequiredService<IHostEnvironment>().IsProduction())
                    logger.LogWarning("Checkpoint anchor mode is SharedDatabase; checkpoint encryption and generation guards remain active, but independent database rollback detection is unavailable.");
                rooms.RestoreRuntime(plaintext, replace: _handedOver); _generation=row.Generation; _checkpointEstablished=true;
            }
            else if (services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>().IsProduction())
                throw new InvalidOperationException("Production checkpoint missing; restore a trusted backup before startup.");

    }

    private sealed record CheckpointRow(string Json,long Generation);
    private async Task Save(CancellationToken ct, bool handover = false)
    {
        if(Source is not {} source) return;
        if (Volatile.Read(ref _checkpointFault)) throw new InvalidOperationException("Checkpoint recovery fault is latched.");
        if (RequiresWriter && _writerLease is null)
            throw new InvalidOperationException("Checkpoint writer ownership is required.");
        var generation=checked(_generation+1);
        var json=Encrypt(rooms.ExportRuntime(handover),generation);
        await using var owned = _writerLease is null ? await source.OpenConnectionAsync(ct) : null;
        var db = _writerLease?.Connection ?? owned!;
        if (_writerLease is not null) await _writerLease.VerifyOwnershipAsync(ct);
        int affected;
        try
        {
            // Commit the primary checkpoint first. If the process stops before the
            // anchor update, startup can reconcile exactly one generation of lag.
            affected=await WriteCheckpoint(db,json,generation,_generation,_checkpointEstablished,ct);
            if (affected==1 && _anchor is not null)
                await _anchor.AdvanceAsync(_generation,_anchorDigest!,generation,json,ct);
        }
        catch when (_anchor is not null)
        {
            Volatile.Write(ref _checkpointFault,true);
            Interlocked.Exchange(ref _lastSuccess,0);
            throw;
        }
        if(affected!=1)
        {
            Volatile.Write(ref _checkpointFault,true);
            Interlocked.Exchange(ref _lastSuccess,0);
            // Never adopt a newer generation without restoring its authenticated state.
            var actual = await db.QuerySingleOrDefaultAsync<long?>(new CommandDefinition(
                "select generation from uno.runtime_checkpoint where id=1", cancellationToken:ct));
            logger.LogError("Checkpoint write rejected: expected generation {ExpectedGeneration}, observed generation {ObservedGeneration}, affected rows {AffectedRows}, backend PID {BackendPid}",
                _generation, actual, affected, db.ProcessID);
            throw new InvalidOperationException("Checkpoint missing or generation conflict.");
        }
        _checkpointEstablished=true;
        if (_anchor is not null) _anchorDigest=CheckpointAnchor.Digest(json);
        _generation=generation;
        Interlocked.Exchange(ref _lastSuccess, Environment.TickCount64);
    }
    public static Task<int> WriteCheckpoint(NpgsqlConnection db,string json,long generation,long previous,bool established,CancellationToken ct) =>
        db.ExecuteAsync(new CommandDefinition(established ? """
            update uno.runtime_checkpoint set state=cast(@Json as jsonb),generation=@Generation,updated_at=now()
            where id=1 and generation=@Previous
            """ : """
            insert into uno.runtime_checkpoint(id,state,generation) values(1,cast(@Json as jsonb),@Generation)
            on conflict(id) do nothing
            """,new {Json=json,Generation=generation,Previous=previous},cancellationToken:ct));

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        while(await timer.WaitForNextTickAsync(ct))
        {
            try {
                if (_handedOver)
                {
                    if (Source is not {} recoverySource || Volatile.Read(ref _checkpointFault)) continue;
                    var candidate = await RuntimeWriterLease.TryRecoverAsync(recoverySource, ct);
                    if (candidate is null) continue;
                    _writerLease = candidate;
                    try
                    {
                        await RestoreCheckpointAsync(candidate.Connection, ct);
                        Interlocked.Exchange(ref _lastSuccess, Environment.TickCount64);
                        _handedOver = false;
                        Admission?.Activate();
                        logger.LogInformation("Runtime ownership recovered after replacement exited");
                    }
                    catch
                    {
                        await ReleaseLease();
                        throw;
                    }
                    continue;
                }
                if (_writerLease is not null && await _writerLease.HandoverRequestedAsync(ct))
                {
                    logger.LogInformation("Deployment handover requested; draining runtime operations");
                    if (Admission is {} admission) await admission.DrainAsync().WaitAsync(ct);
                    await Save(ct, handover: true);
                    // A cancelled contender need not interrupt the current owner.
                    if (!await _writerLease.HandoverRequestedAsync(ct))
                    {
                        await Save(ct);
                        Admission?.Activate();
                        continue;
                    }
                    _handedOver = true;
                    await ReleaseLease();
                    logger.LogInformation("Runtime writer released for replacement");
                    continue;
                }
                rooms.CleanupEmptyRooms(); await Save(ct);
                if (Source is {} source && Environment.TickCount64 >= _nextSocialCleanup)
                {
                    _nextSocialCleanup = Environment.TickCount64 + 60000;
                    await using var db = await source.OpenConnectionAsync(ct);
                    await CleanupExpiredInvitations(db, ct);
                }
            }
            catch(Exception ex) when(ex is not OperationCanceledException)
            {
                logger.LogError(ex,"Runtime checkpoint failed");
                if (Volatile.Read(ref _checkpointFault) || (_writerLease is not null && (_writerLease.Connection.State != System.Data.ConnectionState.Open || Admission?.Active == false)))
                {
                    if (Admission is {} admission) await admission.DrainAsync().WaitAsync(ct);
                    Volatile.Write(ref _checkpointFault, true);
                    await ReleaseLease();
                    services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                    return;
                }
            }
        }
    }
    public static Task<int> CleanupExpiredInvitations(NpgsqlConnection db, CancellationToken ct) =>
        db.ExecuteAsync(new CommandDefinition("delete from uno.live_room_invitations where expires_at<=now() and id in (select id from uno.live_room_invitations where expires_at<=now() order by expires_at limit 1000)", cancellationToken:ct));

    public override async Task StopAsync(CancellationToken ct)
    {
        try { await base.StopAsync(ct); if (Admission is {} admission) await admission.DrainAsync().WaitAsync(ct); if (!_handedOver && !Volatile.Read(ref _checkpointFault)) await Save(ct, handover: true); }
        finally { await ReleaseLease(); }
    }

    private async Task ReleaseLease()
    {
        if (_writerLease is {} lease)
        {
            _writerLease = null;
            await lease.DisposeAsync();
        }
    }
}
