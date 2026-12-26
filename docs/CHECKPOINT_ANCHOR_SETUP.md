# Checkpoint anchor modes

UNO supports two explicit checkpoint recovery modes.

## Current low-traffic mode: shared database

For the current production stage, use the existing primary Supabase database. No second database, anchor schema, or anchor connection string is required.

Set this Render environment variable:

- `Security__CheckpointAnchorMode=SharedDatabase`

Do not set `Security__AnchorConnectionString` in this mode.

The application continues to encrypt checkpoint payloads, authenticate them with the checkpoint key, bind encrypted envelopes to their generation, and use generation-conditional writes. Startup restores the checkpoint from the primary database. This mode does **not** provide independent detection of a privileged rollback or corruption affecting that same database; it is a deliberate infrastructure-cost trade-off for the current low-traffic stage.

Do not remove or weaken checkpoint encryption, generation checks, writer ownership, or readiness checks when using this mode.

## Future scale-up mode: independent database

When production traffic and recovery requirements justify the additional infrastructure, provision a separately administered PostgreSQL host (ideally a separate Supabase project). Do not use another schema or database on the primary host.

1. Run `database/anchor/001_checkpoint_anchor.sql` on the independent database after supplying the initial generation and digest.
2. Read the current checkpoint identity from the primary database using this read-only query:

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

3. Initialize the anchor row exactly once using the returned generation and digest. The setup SQL does not overwrite an existing row. Do not delete/reinitialize an existing anchor to bypass a mismatch.
4. Create a dedicated anchor login with only schema USAGE and table SELECT/UPDATE. It must not own the table or have DDL, insert, delete, truncate, role-management, or bypass-RLS privileges.
5. In Render, set:
   - `Security__CheckpointAnchorMode=IndependentDatabase`
   - `Security__AnchorConnectionString` to the independent host using TLS `SSL Mode=VerifyFull` and the dedicated least-privilege login.
6. Keep `Security__CheckpointKey` unchanged. Deploy during a maintenance window, verify `/api/health/ready` returns 200, and inspect logs for anchor mismatch or recovery-fault messages.

In independent mode, startup verifies the anchor. The application commits the primary checkpoint first and advances the independent anchor second. If the process stops between those writes, startup reconciles exactly one generation of anchor lag, conditional on the anchor still matching its previous generation and digest. Anchor-ahead states, larger generation gaps, missing rows, and digest mismatches remain fail-closed.

## Moving from shared to independent mode

Keep the API stopped or in a maintenance window while initializing the independent anchor to the exact current primary checkpoint generation/digest. Then set both Render variables to independent mode and deploy. Do not point the anchor setting at the primary database host, and do not manually reset an existing anchor after a mismatch.
