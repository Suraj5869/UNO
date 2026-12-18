# Independent checkpoint anchor setup

Production now requires `Security:AnchorConnectionString`. It must point to a separately administered PostgreSQL host (ideally a separate Supabase project), not another database/schema on the primary host. Use TLS `VerifyFull` and a dedicated login with only SELECT/UPDATE on `uno_anchor.checkpoint`.

## 1. Provision the independent database

Create a separate PostgreSQL project/instance. Do not reuse the primary Supabase host. Connect as its database administrator and run `database/anchor/001_checkpoint_anchor.sql` after supplying the initial generation and digest as described below. Grant the dedicated anchor login only schema USAGE and table SELECT/UPDATE. The application must not own the anchor table or have DDL privileges.

## 2. Read the current checkpoint identity from the primary database

Run this read-only query on the primary UNO database. It returns metadata and a digest, not checkpoint plaintext or encryption keys:

```sql
select
  generation as checkpoint_generation,
  upper(encode(digest(convert_to(
    concat_ws(':',
      state->>'Version',
      state->>'Nonce',
      state->>'Ciphertext',
      state->>'Tag',
      coalesce(state->>'Generation','0')
    ), 'UTF8'), 'sha256'), 'hex')) as checkpoint_digest
from uno.runtime_checkpoint
where id = 1;
```

Use the returned values to initialize the new anchor database exactly once:

```sh
psql "$ANCHOR_ADMIN_CONNECTION" \
  -v checkpoint_generation=<returned-generation> \
  -v checkpoint_digest=<returned-digest> \
  -f database/anchor/001_checkpoint_anchor.sql
```

If the anchor row already exists, the script does not overwrite it. Do not delete/reinitialize an existing anchor to bypass a mismatch. If no primary checkpoint row exists, stop and restore a trusted backup first.

## 3. Configure Render

Add the Render environment variable `Security__AnchorConnectionString` (ASP.NET Core double-underscore form of `Security:AnchorConnectionString`). Use the independent host, dedicated anchor login, database name, password, and `SSL Mode=VerifyFull`. Do not paste the connection string into chat, logs, source control, or screenshots.

Keep the existing `Security__CheckpointKey` unchanged. Do not alter the primary database connection string.

## 4. Deploy and verify

The API will now refuse production startup if the independent anchor setting is missing, points to the primary host, uses weaker TLS, or uses a privileged built-in login. With the anchor initialized to the exact primary checkpoint generation/digest, startup verifies it. Confirm `/api/health/ready` returns 200 and restart the API once during a maintenance window. Confirm logs contain no anchor mismatch or recovery-fault messages.

The application advances the primary checkpoint first and then advances the anchor. If it stops between those writes, startup reconciles exactly one generation of anchor lag, conditional on the anchor still matching its previous generation and digest. Anchor-ahead state, larger generation gaps, missing rows, and digest mismatches remain fail-closed.

**Do not deploy this production configuration change until the independent database is provisioned, initialized, and its Render environment variable is set.** This is intentionally a startup gate: running without rollback detection is not considered a safe production state.
