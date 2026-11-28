using Dapper;
using Npgsql;

public sealed class DatabaseSecurityTests
{
    [Fact]
    public async Task RuntimeRoleCannotModifyCatalogOrSchemaAndPublicCannotReadSecrets()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI"));
            return;
        }
        await using var db = new NpgsqlConnection(cs);
        await db.OpenAsync();
        Assert.False(await db.ExecuteScalarAsync<bool>("select rolsuper or rolbypassrls or rolcreaterole or rolcreatedb from pg_roles where rolname='uno_runtime'"));
        Assert.False(await db.ExecuteScalarAsync<bool>("select has_schema_privilege('uno_runtime','uno','CREATE')"));
        Assert.False(await db.ExecuteScalarAsync<bool>("select has_table_privilege('uno_runtime','uno.cosmetic_items','UPDATE')"));
        Assert.True(await db.ExecuteScalarAsync<bool>("select has_table_privilege('uno_runtime','uno.runtime_checkpoint','SELECT,INSERT,UPDATE')"));
        foreach (var role in new[] { "anon", "authenticated" })
        foreach (var table in new[] { "users", "refresh_tokens", "auth_sessions", "runtime_checkpoint", "email_verification_tokens" })
        {
            Assert.False(await db.ExecuteScalarAsync<bool>("select has_table_privilege(@role,@table,'SELECT,INSERT,UPDATE,DELETE')",new {role,table="uno."+table}));
            Assert.True(await db.ExecuteScalarAsync<bool>("select relrowsecurity from pg_class where oid=cast(@table as regclass)",new {table="uno."+table}));
        }
        Assert.False(await db.ExecuteScalarAsync<bool>("select has_table_privilege('uno_runtime','uno.runtime_checkpoint','DELETE,TRUNCATE')"));
        Assert.True(await db.ExecuteScalarAsync<bool>("select indisunique and indisvalid from pg_index where indexrelid='uno.live_invite_unique'::regclass"));
        Assert.True(await db.ExecuteScalarAsync<bool>("select to_regclass('uno.live_invite_expiry_idx') is not null"));
        foreach (var privilege in new[] { "SELECT", "INSERT", "UPDATE" })
            Assert.True(await db.ExecuteScalarAsync<bool>("select has_table_privilege('uno_runtime','uno.runtime_checkpoint',@privilege)",new {privilege}));
        await using (var tx = await db.BeginTransactionAsync())
        {
            await db.ExecuteAsync("insert into uno.runtime_checkpoint(id,state,generation) values(1,'{}',1) on conflict(id) do update set generation=uno.runtime_checkpoint.generation+1",transaction:tx);
            var rejected = await Assert.ThrowsAsync<PostgresException>(()=>db.ExecuteAsync("update uno.runtime_checkpoint set generation=generation-1 where id=1",transaction:tx));
            Assert.Equal("23514",rejected.SqlState);
            await tx.RollbackAsync();
        }
        await db.ExecuteAsync("set role uno_runtime");
        try
        {
            await db.ExecuteScalarAsync<long>("select count(*) from uno.runtime_checkpoint");
            await db.ExecuteScalarAsync<long>("select count(*) from uno.users");
            var denied = await Assert.ThrowsAsync<PostgresException>(()=>db.ExecuteAsync("update uno.cosmetic_items set id=id where false"));
            Assert.Equal("42501",denied.SqlState);
        }
        finally { await db.ExecuteAsync("reset role"); }
    }
}
