# E-mail code sign-in: second security round

Verified against application commit `c55b35d5d11c4715b8519bf4e0ff3b22a3c48341`.

| Running container | Image ID |
| --- | --- |
| Identity | `sha256:f0d0228fb5d856b26f0d96f35865ec79de5f8cf4e6564d8b06d42d9ee2b18825` |
| Mailer | `sha256:8e63c2198e5f01a61513ec3f05a1f77742189927b1c587b74103d4b6456bf9ed` |
| Gateway | `sha256:84fee74615258792b94dabb77c60c6f0806d1fb35bb35055ed286a7f84b706cf` |
| Notification | `sha256:7e1f093a088db6f33542f6713533d2153f623b3cea0053d5bae3691d6a7eab46` |

These four images were built from `git archive` of the commit. The `org.opencontainers.image.revision` label of each running image was checked against that commit. The web image was reused because the frontend source and public OpenAPI contracts did not change.

## Recorded results

- **Quality.** Solution build completed with zero warnings. All 785 .NET tests passed. `npm run check` passed. OpenAPI generation completed without a tracked diff.
- **Mailer credential and request.** `SignInCodeSecurityConfigurationTests` checks the dedicated route's scheme and accepts the dedicated credential while rejecting a credential signed with the general internal key. `EmailSignInCodeTests` denies an unknown, unbound, expired or already used request and enforces a ten-minute maximum. The live test observed a single issued request, the saved deadline and a 32-byte code hash. Mail and queue contract tests check that the code has no serialized field in those messages.
- **Transport.** The fixture request and notice were both captured from RabbitMQ. Neither contained the six-digit value from the delivered e-mail or a code field. PostgreSQL request and code metadata did not contain the plaintext value. The inspection used temporary queues and a throw-away account.
- **Code and token writes.** Five concurrent verifications gave `200/400/400/400/400` and one active session. When address confirmation, code sign-in and refresh ran concurrently, all three returned 200 in the recorded run and the confirmed change left zero active session rows and zero active refresh tokens. The old refresh token then gave 401. Application tests also check the opposite ordering, where the stamp change wins before either write. The initial TOTP challenge created no session row or cookie. Completing TOTP recorded an `email-code` session.
- **Gateway.** Two clients reached a real Gateway through edge nginx and app nginx in Docker. The downstream service received their distinct client addresses. First client received five 200s and then 429 with `Retry-After`. The second client received 200. Unit tests cover the one-hop default and the empty trust list, including direct loopback.
- **External key ring.** The standalone Identity image refused to start in Production when the key directory was missing and named the required setting. One test key was exported from a disposable PostgreSQL database to a separate Docker volume. After clearing that test database's key table, the existing TOTP enrolment still worked with the file-backed ring and worked again after a second restart. The key table stayed empty.
- **Database migration.** All 64 checks passed on separate PostgreSQL databases. Identity rolled from `AddSignInAlertLimits` through `AuthorizeSignInCodeRequests`, down and up again. Notification rolled from `RemoveUserMessages` to `AuthorEmailInsteadOfName`, down and up again. Existing row counts were checked and the new request table was recreated.
- **Health.** The app health check and Gateway feature flag route returned 200. Google availability was still true on the local stack after the refresh.

## Response timing

Each measurement compares 150 responses for a test account and 150 for unknown addresses on the local Docker network.

| Endpoint | Status | Known median (ms) | Unknown median (ms) | Absolute rank-sum z |
| --- | --- | ---: | ---: | ---: |
| Sign-in code request | 204 | 6.47 | 6.30 | 0.17 |
| Forgot password | 204 | 4.90 | 4.85 | 0.22 |
| Resend activation e-mail | 204 | 3.48 | 3.45 | 0.70 |

The earlier audit image measured 7.05 ms versus 6.83 ms for the sign-in code request. Its raw output is in [the first-round record](result-security-round-2026-12-15.txt).

## Before release

- Set the dedicated issuer credential in Identity and Mailer. Provision the persistent Identity key ring and verify exported keys with an existing test enrolment before removing database-backed keys in production.
- Configure `ForwardLimit=2` and the precise addresses of the intended proxies for the documented production chain. Verify with two clients through production TLS and check the client address at the Gateway and downstream. This proof used local HTTP and a downstream fixture.
- The Mailer obtains the code just before delivery. A failure after issuance requires a fresh request after the cooldown. Account changes during SMTP invalidate the old code.
