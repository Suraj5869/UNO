# Batch 14/15 — initial foundation

Classic remains the only enabled variant. API requests default to Classic; unsupported variants fail closed. Room/game checkpoints retain a default for legacy payloads. Match persistence and matchmaking carry the variant. Engine calls resolve through a common interface. No new game rules are enabled.

Production smoke runs daily at 03:30 UTC with isolated gameplay enabled. Verified-account coverage requires dedicated repository secrets. Push smoke remains scoped to test changes; deployment-aware triggering is a follow-up to avoid testing stale deployments.

Release gates: CI and security green, manual production gameplay run with credentials, branch protection, load testing, cleanup and lease regression tests, monitoring and stable release tag. Native mobile and variant-specific bot policies, UI and card/state models remain follow-up work. Do not merge until CI is green.
