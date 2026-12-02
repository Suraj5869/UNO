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
    public async Task VerifyAsync(long generation,string json,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        var anchor=await db.QuerySingleOrDefaultAsync<AnchorRow>(new CommandDefinition(
            "select generation,digest from uno_anchor.checkpoint where id=1",cancellationToken:ct));
        Verify(anchor,generation,json);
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
