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
