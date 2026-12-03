# Batch 14/15 release gates

Classic remains the only enabled variant. The common typed engine, card and state contracts allow variant-owned models without changing Classic checkpoint JSON. Classic matching rules are shared by engine and bot policy. Future variants must supply their own concrete models, action semantics, snapshot mapping and checkpoint codec before activation.

## Production acceptance
- Require backend, web, e2e and security checks on the exact PR head.
- Enable main branch protection in GitHub Settings > Branches (require CI checks and prevent force pushes).
- Merge only after CI succeeds; confirm Render and Vercel deployed the merge SHA.
- Run Production Smoke Tests on main with gameplay enabled and dedicated verified-account secrets. Inspect skipped tests; verified-account coverage is mandatory.
- Run the optional load_probe input: 20 read-only requests, four concurrent, five waves, 100% HTTP 200 and p95 below 10 seconds. This is a bounded readiness probe, not a full gameplay stress test.
- Confirm scheduled production smoke results and configure failure notifications. Check Render logs and database health.
- Perform larger multiplayer stress testing in an isolated staging environment before claiming capacity.
- Tag the verified main SHA as the stable Classic release after acceptance.

Do not enable Flip or No Mercy until their dedicated implementation and tests pass.
