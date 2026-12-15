# Batch 16 — Classic UNO stabilization

Human and bot declarations use GameAction/UnoCalled with the room player ID. The shared board displays the declaration at the player's avatar. The server supplies UNO and turn deadlines; accepted snapshots synchronize the client clock, including reconnects. Bots can catch expired declarations using the same engine validation as humans.

## Required acceptance matrix (not yet verified)

Run each scenario in matchmaking, private rooms and practice where applicable:

- Play to one card; declare before the server deadline; observe the avatar notice and disabled declaration button.
- Miss the deadline; another player catches; exactly two cards are added. Reject early, self and duplicate catches.
- In practice, observe bot declaration and bot catch of a missed human declaration.
- Observe the turn ring immediately after turn change; reconnect during a turn and during the UNO grace period.
- Verify completion, rematch, official and house rules, draw penalties and Wild Draw Four challenges.
- Verify restart recovery and absence of opponent hand disclosure.

## Release gates

Require successful backend, web, E2E, dependency, secret and CodeQL checks on the exact PR head. Dedicated automated regression coverage must be reviewed before merge. Verify Render and Vercel deploy the merged SHA, run authenticated production smoke tests and record results. Do not treat this checklist as evidence of a passing test.
