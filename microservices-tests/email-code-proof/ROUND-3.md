# Sign-in security: re-run for the session race fix

Verified against application commit `9748a81ba617fb6e3e22d2fa4b0ec310690c5ecf`
("fix(backend): sign-out of a device writes the new stamp before revoking tokens").
Image identifiers and labels are in `result-images-9748a81.txt`. The four .NET
images and the web image were built from `git archive` of that commit with the
`org.opencontainers.image.revision` label, and the stack containers were recreated
from them (`docker compose --profile apps up -d --no-build`). PhotoDrop,
ActionTokens and FeatureFlags were not rebuilt (no change in them).

## Raw output of this run

| Proof | File | Result |
| --- | --- | --- |
| E-mail code live proof | `result-email-code-9748a81.txt` | 25 PASS, 0 FAIL |
| Security round proof | `result-security-round-9748a81.txt` | 28 PASS, 0 FAIL |
| Round 2 live | `result-round2-live-9748a81.txt` | 9 PASS, 0 FAIL |
| Response timing (150+150 per endpoint) | `result-round2-timing-9748a81.txt` | 3 PASS, all abs z < 1 |
| Transport (RabbitMQ and PostgreSQL) | `result-round2-transport-9748a81.txt` | 3 PASS |
| Proxy chain | `result-round2-proxy-9748a81.txt` | 2 PASS |
| External key ring | `result-round2-keys-9748a81.txt` | 3 PASS |
| Migrations (64 checks, up to AuthorizeSignInCodeRequests) | `../migration-proof/result-9748a81.txt` | 64 PASS, 0 FAIL |

### Known incident in this run (kept for review)

The first transport run (`result-round2-transport-9748a81-attempt1-failed.txt`)
failed with "The fixture mail did not arrive". Cause: the local Mailer could no
longer write to the bind-mounted `deploy/local/mail-pickup` directory (the consumer
fault in the `AccountNoticeEmail_error` queue says `IOException: Permission denied`),
and in the same period Docker restarted the Postgres and RabbitMQ containers, which
left the app containers with stale connections. It is a problem of the local stack,
not of the code under test. After restarting the Mailer, Identity, Notification and
Gateway containers (the images were not changed) the transport proof was run again
and passed; that output is in `result-round2-transport-9748a81.txt`. The two failed
intermediate runs were overwritten. The other proofs ran before the incident
or do not use the pickup directory (proxy, keys, migrations use their own
containers or databases). The 3 leftover messages in each `*_error` queue come from
that incident. The migration proof header says `commit: 9748a81  dirty: 0 files`.

## Tests of the fix

- `dotnet build MyApp.sln`: 0 warnings, 0 errors.
- `dotnet test MyApp.sln`: all green (Identity 339, PhotoDrop 114, Mailer 183,
  Notification 88, Gateway 23, Shared 29, ActionTokens 15, FeatureFlags 1).
- `SignOutRaceTests` (7 tests, a real PostgreSQL, scratch database per run): both
  orders of a sign-out and a refresh-token renewal. With the old order (revoke
  before writing the stamp) and without the session condition, 3 of them fail.

## Not assessed by Security

Commit `90820e8` (5 frontend files: long code recipient at 320 px, ready
announcement only on the active step) and the V3 shell commit `dccaed3`.
