# Migration 011 runbook

Do not apply until the final CI commit is green and the procedure has been rehearsed on a staging copy. Never delete the runtime checkpoint merely to make startup succeed.

1. Verify migrations 001–010 are applied. Confirm the dedicated runtime login has inherited uno_runtime permissions and is not an owner or privileged role. Configure VerifyFull TLS with the appropriate CA and hostname.
2. Schedule maintenance. Block new clients, allow games and pending match rewards to finish, and stop the old API gracefully. Confirm it has stopped and no other writer exists. Take a protected database backup including the encrypted checkpoint; retain the existing checkpoint key separately. Do not publish either.
3. Record checkpoint metadata only:
   `select id, state->>'Version' as envelope_version, updated_at from uno.runtime_checkpoint;`
4. Apply database/migrations/011_checkpoint_security.sql with the migration owner. Confirm the existing row has generation zero. Do not rerun earlier role-grant migrations after 011.
5. Deploy the new API as a single instance with the unchanged checkpoint key. It accepts authenticated v1 only at generation zero, restores the whole checkpoint including pending results, then writes v2 at generation one or greater.
6. Verify `select id,generation,state->>'Version' as envelope_version,updated_at from uno.runtime_checkpoint;` shows v2 and advancing generation. Check /api/health/ready returns 200, restart once and check recovery, authenticate and verify match reward persistence before reopening traffic.
7. If startup fails, keep traffic closed and investigate. Before the first v2 write a reviewed reversal of migration 011 and old binary may be possible. After v2 writes do not deploy an old binary against the new state. Prefer a forward fix; restoring a full backup is a disaster-recovery operation with explicit data-loss assessment.

The database trigger and authenticated generation reject stale writes and ciphertext replay against a newer row. Restoring an entire privileged database backup is outside this protection. No independent rollback anchor is currently configured.

Check effective privileges using has_table_privilege/has_schema_privilege for the actual runtime login, not merely membership role: inherited grants and ownership can override assumptions. Do not paste connection strings or checkpoint contents into chat.
