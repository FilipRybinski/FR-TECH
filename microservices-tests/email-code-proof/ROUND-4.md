# Sign-in security: re-run for the stale-caller session fix (Security round 3 P2)

Verified against application commit `33e498552193434366b6a5eb107f8768f2b97cc4`
("fix(backend): refuse sign-out from an already signed-out device").
Images (identity, mailer, gateway, notification, web) were built from `git archive` of
that commit with the `org.opencontainers.image.revision` label; ids in
`result-images-33e4985.txt`. The containers were recreated from them.

## The fix

The sign-out transaction writes the new account stamp first (that holds the account
row lock). Right after it, `AccountActions.EnsureCallerSessionActiveAsync` checks the
session of the calling device; a device that was signed out meanwhile gets 401
`SESSION_EXPIRED` and the transaction rolls back (nothing revoked, no new stamp).
`SaveAndEndSessionsAsync(keepCurrent: true)` has the same check. Password change and
Google unlink no longer issue the access cookie before the commit: it is issued after
the guarded commit (`IssueCurrentTokenAsync`, `SaveAndReissueCurrentAsync`).

## Tests (real PostgreSQL 127.0.0.1:5432, scratch database)

`result-unit-tests-33e4985.txt`: `SignOutRaceTests` + `SessionPermissionTests`, per case
output, 21 run, 21 passed, **0 skipped** (the Postgres tests ran). Added: 4 sequential
cases (both orders x single / all others), 2 truly concurrent cases (one holds its
commit, the other must wait and then be refused), 1 password-path case. They assert
401, unchanged stamp, no access cookie for the revoked caller, the device left signed
in still renews. With the guard disabled, all 7 new cases fail (mutation check).
`dotnet build MyApp.sln`: 0 warnings, 0 errors. `dotnet test MyApp.sln`: all green
(Identity 346, PhotoDrop 114, Mailer 183, Notification 88, Gateway 23, Shared 29,
ActionTokens 15, FeatureFlags 1; no skipped).

## Raw proofs of this revision

| Proof | File | Result |
| --- | --- | --- |
| E-mail code live proof | `result-email-code-33e4985.txt` | 25 PASS |
| Security round proof | `result-security-round-33e4985.txt` | 28 PASS |
| Round 2 live | `result-round2-live-33e4985.txt` | 9 PASS |
| Timing | `result-round2-timing-33e4985.txt` | 3 PASS |
| Transport | `result-round2-transport-33e4985.txt` | 3 PASS (5th run; runs 1-4 failed, see below) |
| Proxy chain | `result-round2-proxy-33e4985.txt` | 2 PASS |
| External key ring | `result-round2-keys-33e4985.txt` | 3 PASS |
| Migrations | `../migration-proof/result-33e4985.txt` | 64 PASS |

### Incident kept for review

The transport proof failed 4 times with "The fixture mail did not arrive"
(`result-round2-transport-33e4985-attempt{1..4}-failed.txt`) and passed on the 5th run, unchanged.
**The cause is NOT established.** What the Identity log shows: for the failed runs the
fixture sign-in request was consumed and logged `NotEligible` (no mail was sent, so this is
not a Mailer write failure). Runs 1-4 happened straight after the timing proof and right after
container restarts; MassTransit inbox retries (`40001 could not serialize access`) were logged
around them. Hypothesis (unproven): the request was consumed late, after the script gave up and
deleted its fixture account, hence `NotEligible`. It does not explain run 1, where the
`NotEligible` came 9 s after the request. Treat the transport proof as flaky on a cold stack;
a run counts only on a warm stack, and the new revision runs it in `ROUND-5.md`.
