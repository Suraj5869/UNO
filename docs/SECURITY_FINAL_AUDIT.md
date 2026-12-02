# Batch 12.6.7 — security audit status (2026-12-02)

V1 release scope frozen. Release decision: Batch 12.6 CLOSED for V1 on 2026-12-02; proceed to deployment preparation. Independent rollback protection is optional and deferred by product decision; privileged whole-database rollback remains a documented residual risk.

| Finding | Status |
|---|---|
| F01 stale invite | UUID rotation implemented |
| F02 room code normalization | implemented |
| F03 friendship removal race | transaction lock implemented |
| F04 cleanup race | expiry predicate implemented; dedicated race test outstanding |
| F05 startup lease leak | release on startup failure; lifecycle test outstanding |
| F06 checkpoint deletion | conditional update and latched fault; backend CI passed at fbb5c10 |
| F07 privileged rollback | optional implementation retained; provisioning deferred to post-launch |
| F08 proxy validation | implemented, backend CI passed at fbb5c10 |
| F09 limiter cleanup | bounded LRU cleanup, backend CI passed at fbb5c10 |
| F10 limiter capacity | known credential fallback, backend CI passed at fbb5c10 |
| F11 ws advisory GHSA-37g9-w4hg-h9qr | patched 7.5.14, registry integrity from Actions 46897568651; verified by final security workflow |

## Independent anchor rollout
Use a separately administered durable PostgreSQL instance with a different host and credentials; a separate schema in the main database is not sufficient. Establish TLS VerifyFull. The anchor runtime login must have only CONNECT, schema USAGE and table SELECT and UPDATE on generation,digest; no INSERT, DELETE, TRUNCATE or ownership. Provision as administrator:

```sql
create schema uno_anchor;
create table uno_anchor.checkpoint (
 id integer primary key check(id=1),
 generation bigint not null check(generation>=0),
 digest text not null check(digest ~ '^[0-9A-F]{64}$')
);
revoke all on schema uno_anchor from public;
revoke all on uno_anchor.checkpoint from public;
```

Stop all API writers and take trusted backups. Validate the existing encrypted checkpoint with its original key, then initialize the single anchor row from the verified generation and CheckpointAnchor.Digest(state JSON). Do not initialize from an untrusted restored database. A supported bootstrap utility and live rehearsal remain outstanding. Optional post-launch: configure Security__AnchorConnectionString securely; do not commit it. Leave unset for V1. Different host validation is a guardrail, not proof of independent administration. Fresh production installations also require an explicit checkpoint bootstrap.

The anchor is advanced first using generation and digest compare-and-swap. If either write fails or process crashes between writes, the service fails closed; availability recovery requires trusted operator intervention. No automatic anchor reset. Independent backup and recovery procedure must be rehearsed. Both stores compromised together are outside this guarantee. Per-second anchor writes need capacity and cost evaluation.

## Verification gates
- Build and test 46896377510: backend and web passed; E2E last observed running.
- Security 46896377429: dependency failed on ws, secrets and both CodeQL jobs passed. CodeQL execution success does not prove alerts absent.
- Final acceptance baseline 08306c592ad0298814ef07c8d907b163afe77187: Build and test 46899114942 and Security checks 46899115008; all seven jobs passed.
- Deferred follow-up: independent anchor provisioning and integration tests, additional audit coverage. V1 deployment still requires normal hosting configuration and smoke tests.
- V1 security closure criteria met. Deployment configuration and live smoke tests are the next phase.
