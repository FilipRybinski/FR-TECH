# Sign-in with a code from e-mail: proof

Repeatable proof of the third sign-in method (`docs/ARCHITECTURE.md` D-U11):
e-mail, then a six-digit code, then a session. It runs against the LOCAL stack
through the Gateway, reads the mails the Mailer drops in
`deploy/local/mail-pickup/` and checks the Identity database with
`docker exec`. It needs no secrets: it creates throw-away accounts with a
random password that only lives in memory, and removes them at the end.

```bash
# the stack must be up: bash .claude/skills/local-stack/rebuild.sh   (or docker compose up)
node microservices-tests/email-code-proof/email_code_proof.mjs | tee result.txt
```

Exit code 0 means every check passed. The run takes about 3 minutes because it
waits out the Gateway limit per IP (5 code requests per minute) instead of
failing on it; the last check deliberately floods the endpoint, so run the
script again only after a minute.

What it checks: identical answer for known and unknown addresses; a mail only
for a known, confirmed, active account; the impersonal mail copy; only a
32-byte hash and a 10 minute expiry in the database; the 60 s cooldown; wrong
codes counted; one use only; the session method `email-code`; the new-browser
alert; a new request invalidates the previous code; 5 wrong codes lock the
code; expired codes and codes of an account blocked after the mail are refused;
the code never appears in the Identity, Mailer or Gateway logs; Gateway 429
with `Retry-After`.

`result-*.txt` files are raw outputs of past runs.

## Security round (S1-S7)

`security_round_proof.mjs` checks the fixes of the audit round on the same stack
(`docs/ARCHITECTURE.md` D-U11); `proof-lib.mjs` holds the shared helpers and
`timing_probe.mjs` is the timing client (it runs inside a `node:22-alpine`
container on the compose network, so the measurement does not include the host
network). Run it on a quiet stack (no retrying messages, empty queues) after the
first script; it takes about 8 minutes because it waits out the Gateway limit:

```bash
node microservices-tests/email-code-proof/security_round_proof.mjs | tee result.txt
```

- S1 a code is bound to the account state (access stamp); a change kills the mailed code;
- S2 mail queued while the address changes or the account is blocked: nothing is sent (the Mailer container is paused to hold the message);
- S3 no code in any message copied from the exchanges, in the error queues, or in the Identity and Mailer databases;
- S4 five parallel uses of one code: one 200, four 400, one session;
- S5 account with two-step verification: no session cookie and no session row before step 2;
- S6 response time, known vs unknown address, for the code request, forgot password and resend confirmation (150 + 150 requests, medians and a Mann-Whitney test);
- S7 extra `X-Forwarded-For` entries do not give a new Gateway bucket. This only proves the extra-entry case; the untrusted-peer cases are covered by `ForwardedHeadersTrustTests` because the host peer is a trusted proxy in the local compose network.

The migration Up / Down / Up record is in `microservices-tests/migration-proof/`.

`result-images-2026-12-15.txt` lists the commit and the image identifiers the
recorded runs used (images built with `git archive <sha> | docker build`, no
clone or worktree).

## Second security round

The current evidence and the image identifiers are in [the second-round report](ROUND-2.md).

Run these from the root of the local checkout with Docker running:

```bash
node microservices-tests/email-code-proof/round2_live.mjs
node microservices-tests/email-code-proof/round2_timing.mjs
node microservices-tests/email-code-proof/round2_transport.mjs
node microservices-tests/email-code-proof/round2_proxy.mjs
node microservices-tests/email-code-proof/round2_keys.mjs
bash microservices-tests/migration-proof/migration_proof.sh
```

The first three use throw-away accounts on the local stack. Run them sequentially on a quiet stack. The proxy proof uses two actual nginx processes and an isolated Docker network. The key proof uses its own database, application containers and key volume with synthetic credentials. The migration proof creates its own databases and rolls the schemas forward, back and forward again.
