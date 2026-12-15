# Sign-in security evidence for the account handlers

Candidate: `c013fac6197fb5f762093b21a8c4f5eaee4cada0`.
The code for guarded account writes is in `33e4985`. This candidate adds PostgreSQL coverage for the change-password and Google-unlink handlers.

- Revoked caller: the account stamp and credential data stay unchanged, the outbox records no new rows, and no new access cookie is issued.
- Active caller: both handlers issue the cookie only after commit. The tests hold the commit open and observe the account from another PostgreSQL connection.
- These tests use a test publisher writing to the real PostgreSQL outbox table. The live results below cover the separately configured local services.
- `result-unit-tests-targeted-c013fac.txt`: 25 passed, zero skipped, including the session permission tests.
- `result-unit-tests-full-c013fac.txt`: 806 passed, zero skipped.

| Local proof | Result |
| --- | --- |
| `result-email-code-c013fac.txt` | 25 passed |
| `result-security-round-c013fac.txt` | 28 passed |
| `result-round2-live-c013fac.txt` | 9 passed |
| `result-round2-timing-c013fac.txt` | 3 passed |
| `result-round2-transport-c013fac-diagnostic.txt` | 3 passed on the fourth run. The first three runs stopped before the assertions when the fixture email did not arrive. The cause is unconfirmed. |
| `result-round2-proxy-c013fac.txt` | 2 passed |
| `result-round2-keys-c013fac.txt` | 3 passed |
| `../migration-proof/result-c013fac.txt` | 64 passed, including AuthorizeSignInCodeRequests |

Image identifiers and labels are in `result-images-c013fac.txt`. The round 4 report links to the older successful transport run on `33e4985`.
