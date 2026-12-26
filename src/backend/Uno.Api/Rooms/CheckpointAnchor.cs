using Dapper;
using Npgsql;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Uno.Api.Rooms;

// Independently administered PostgreSQL database. Never automatically create or reset the anchor.
public sealed class CheckpointAnchor(string connectionString)
{
    public sealed record AnchorRow(long Generation,string Digest);
    public enum RecoveryAction { AlreadyCurrent, AdvanceOneGeneration }

    // A primary checkpoint may be exactly one generation ahead when the process
    // committed it and stopped before advancing the independent anchor.
    // No other mismatch is safe to reconcile automatically.
    public static RecoveryAction GetRecoveryAction(AnchorRow? anchor,long generation,string json)
    {
        if (anchor is null)
            throw new InvalidOperationException("Independent checkpoint anchor is missing; trusted recovery required.");

        var digest=Digest(json);
        if (anchor.Generation==generation)
        {
            if (!string.Equals(anchor.Digest,digest,StringComparison.Ordinal))
                throw new InvalidOperationException("Independent checkpoint anchor mismatch; trusted recovery required.");
            return RecoveryAction.AlreadyCurrent;
        }

        if (anchor.Generation==generation-1)
            return RecoveryAction.AdvanceOneGeneration;

        throw new InvalidOperationException("Independent checkpoint anchor generation mismatch; trusted recovery required.");
    }
    public static string Digest(string json)
    {
        using var document=JsonDocument.Parse(json);
        var root=document.RootElement;
        // PostgreSQL jsonb may reorder properties and whitespace.
        var canonical=string.Join(":",root.GetProperty("Version").GetInt32(),
            root.GetProperty("Nonce").GetString(),root.GetProperty("Ciphertext").GetString(),
            root.GetProperty("Tag").GetString(),root.TryGetProperty("Generation",out var g)?g.GetInt64():0);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
    public static void Verify(AnchorRow? anchor,long generation,string json)
    {
        if(anchor is null || anchor.Generation!=generation ||
            !string.Equals(anchor.Digest,Digest(json),StringComparison.Ordinal))
            throw new InvalidOperationException("Independent checkpoint anchor mismatch; trusted recovery required.");
    }
    public async Task ReconcileAsync(long generation,string json,CancellationToken ct)
    {
        AnchorRow? anchor;
        await using (var db=new NpgsqlConnection(connectionString))
        {
            await db.OpenAsync(ct);
            var safe=await db.ExecuteScalarAsync<bool>(new CommandDefinition("""
                select
                    has_schema_privilege(current_user,'uno_anchor','USAGE')
                    and not has_schema_privilege(current_user,'uno_anchor','CREATE')
                    and has_table_privilege(current_user,'uno_anchor.checkpoint','SELECT')
                    and has_table_privilege(current_user,'uno_anchor.checkpoint','UPDATE')
                    and not has_table_privilege(current_user,'uno_anchor.checkpoint','INSERT,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                    and not exists (
                        select 1 from pg_roles r
                        where (r.rolsuper or r.rolbypassrls or r.rolcreaterole or r.rolcreatedb)
                          and pg_has_role(current_user,r.oid,'MEMBER')
                    )
                    and not exists (
                        select 1 from pg_class c
                        join pg_namespace n on n.oid=c.relnamespace
                        where n.nspname='uno_anchor' and c.relname='checkpoint'
                          and (c.relowner=(select oid from pg_roles where rolname=current_user)
                               or pg_has_role(current_user,c.relowner,'MEMBER'))
                    )
                """,cancellationToken:ct));
            if(!safe)
                throw new InvalidOperationException("Unsafe effective database checkpoint anchor privileges.");
            anchor=await db.QuerySingleOrDefaultAsync<AnchorRow>(new CommandDefinition(
                "select generation,digest from uno_anchor.checkpoint where id=1",cancellationToken:ct));
        }

        var action=GetRecoveryAction(anchor,generation,json);
        if (action==RecoveryAction.AdvanceOneGeneration)
        {
            // The conditional update proves the anchor has not changed since it
            // was read. A concurrent or unexpected change remains fail-closed.
            await AdvanceAsync(anchor!.Generation,anchor.Digest,generation,json,ct);
        }
    }
    public async Task AdvanceAsync(long previous,string previousDigest,long next,string json,CancellationToken ct)
    {
        if(next!=checked(previous+1)) throw new InvalidOperationException("Invalid anchor generation.");
        await using var db=new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        var affected=await db.ExecuteAsync(new CommandDefinition("""
            update uno_anchor.checkpoint set generation=@Next,digest=@Digest
            where id=1 and generation=@Previous and digest=@PreviousDigest
            """,new {Next=next,Digest=Digest(json),Previous=previous,PreviousDigest=previousDigest},cancellationToken:ct));
        if(affected!=1) throw new InvalidOperationException("Independent checkpoint anchor advance rejected.");
    }
}
