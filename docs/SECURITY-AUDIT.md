# FR-TECH security and quality audit (repo FR-TECH)

Last full audit: **2026-12-07**. Scope: the whole backend (`microservices/`), frontend (`frontend/`), nginx/Gateway configuration, the local stack. Method: code review (SQL queries, per-endpoint authorization, input validation, HTML rendering, files, redirects, OAuth, tokens), unit tests for every fix, live checks on `deploy/local`. How the system works: [ARCHITECTURE.md](ARCHITECTURE.md).

Legend: ✅ fixed in this audit · 🟢 checked, no issues · 🟡 risk accepted / pending decision · 🔧 recommendation (larger change, not done).

## 1. Summary

| Area | Status |
|---|---|
| SQL injection | 🟢 none: EF Core LINQ, raw SQL only via `FormattableString`/parameters, `ILIKE` with escaping of `%`/`_`/`\` |
| Authorization and IDOR | 🟢 every owner query filtered by `OwnerUserId` from the JWT (foreign id → 404); admin: cannot modify themselves or the last admin |
| Internal tokens | ✅ a session JWT could pose as an internal one with the shared key in dev → `token_use=internal` claim, different keys, `/internal/` blocked in the Gateway |
| CORS | ✅ prefix matching (`https://localhost.evil.com` passed with credentials) → exact origins |
| Limits / DoS | ✅ no limits at the entry point → rate limiter in the Gateway; ✅ collection PIN: per-IP limit in addition to per-device |
| XSS | ✅ PhotoDrop cover and thumbnails with a type set by the organizer (e.g. `text/html`, `image/svg+xml`) → allow-list of types; ✅ user names in `[innerHTML]` of the admin dialog → escaping |
| Validation | ✅ no upper limits on password/e-mail (PBKDF2 on a megabyte password) → 128/254, sign-in 1024; ✅ Drive folder name checked in the frontend |
| Injection into the Drive query | ✅ `'` and `\` in name/id were not escaped in `q=` → `QueryValue` |
| Swagger | ✅ exposed in production → `Development` only |
| Headers | ✅ `Content-Security-Policy: frame-ancestors 'none'; object-src 'none'; base-uri 'self'` alongside `X-Frame-Options` |

## 2. Backend: findings and fixes

### 2.1 Internal vs session token ✅
- **Problem:** the `Internal` policy only checked the signature with the internal key. In `sharedSettings.Development.json` and `deploy/local` the internal key was **identical** to the external one, so a signed-in user's `token` cookie opened `internal/` endpoints (user list, unsubscribe links). Production had different keys, but nothing enforced it.
- **Fix:** `InternalTokenFactory` adds the `token_use=internal` claim; the `Internal` policy requires it, and the default policy rejects an Internal-type identity without the claim. New, random internal keys in dev and `deploy/local`. The Gateway returns 404 for every path with an `internal` segment (regardless of letter case and encoding).
- **Checked live:** a session JWT as `Bearer` straight to `identity:8080/Identity/internal/...` → 401; `/Identity/internal/...` and `/Identity/Internal/...` through :8080 → 404; sign-up → e-mail → confirmation (Identity → ActionTokens with the new claim) works.
- **Deployment:** all services at once (an old service will not send the claim, a new one will require it).

### 2.2 CORS in the Gateway ✅
`SetIsOriginAllowed(o => urls.Any(o.StartsWith))` let `https://localhost.evil.com` through (production has `https://localhost` for Capacitor) together with `AllowCredentials`. Now an exact comparison (case-insensitive, ignoring a trailing `/`). Live: `http://localhost:8080` → ACAO, `https://localhost.evil.example` → none.

### 2.3 Rate limiter in the Gateway ✅ (new)
- **Why:** limits existed only in specific places (sign-in per account, PhotoDrop per IP, e-mail cooldown). A single client could flood any endpoint, and ForgotPassword/SignUp could be used to flood mailboxes and enumerate accounts.
- **How:** `Microsoft.AspNetCore.RateLimiting`, chained limiters (`Gateway.Api/Security/Extensions.cs`):
  - general token bucket per IP: 1200 requests/min, burst 300 (hub WebSockets excluded);
  - fixed window per IP for account `POST`s: `SignIn` 20/min, `SignUp` and `ForgotPassword` 5/min, `SignUp/Complete`, `ResetPassword` and `Unsubscribe` 10/min;
  - response 429 `{ code: "TOO_MANY_ATTEMPTS", reason }` (PL/EN) with `Retry-After`, the same format as the rest of the API.
- **Client address:** Gateway: `ForwardedHeaders` (XFF, Proto) believes only the proxies listed in `ForwardedHeadersConfiguration:TrustedProxies` (explicit addresses or CIDR ranges, `ForwardLimit` 1 by default); with an empty list the header is ignored and a warning is logged (before the audit round of 2026-12-15 every private network was trusted, so a client could choose its own bucket). PhotoDrop still trusts the private networks, behind the Gateway only. IPv6 grouped by /64. Fixed along the way: YARP passed the nginx container's IP to the services, so the PhotoDrop per-IP limits counted all guests together.
- **Configuration:** optional `RateLimitingConfiguration` section in the Gateway (`Enabled`, `RequestsPerIpPerMinute`, `BurstPerIp`, `AccountPerIpPerMinute`); without it the default values from code apply.
- **Live:** 7 × `ForgotPassword` → `204 ×5, 429 ×2`, `Retry-After: 60`.
- 🟡 Counters live in the memory of a Gateway instance (with several replicas the limit is multiplied by their number; Redis is an option). If a public proxy outside the private networks is put in front of nginx, add it to the trusted list, otherwise everyone will get its IP.

### 2.4 PhotoDrop ✅
- **PIN:** 5 wrong attempts per *device*, but the client chooses `deviceId`, so a new GUID = 5 new attempts (a 4-digit PIN = 10,000 combinations). Added a limit of 30 wrong attempts per IP within an event (`limits.PinAttemptsPerIp`), 15 min lockout, `attemptsLeft` = the minimum of both. Test: new `deviceId`s from one IP do not bypass the limit.
- **Image type:** the cover and thumbnails were served with the `Content-Type` stored in Drive (controlled by the organizer) → HTML/SVG from our origin was possible. Now an allow-list (`jpeg`, `png`, `webp`, `gif`, `heic`, `heif`, `avif`), everything else `application/octet-stream`.
- **Drive query:** `name = '{marker}'` and `'{folderId}' in parents` without escaping. Now `\` and `'` are escaped (`GoogleDriveProvider.QueryValue`).

### 2.5 Identity ✅
- Password without an upper bound (PBKDF2 on several MB = cheap DoS): new password 8–128, sign-in ≤ 1024, e-mail ≤ 254. The same limits in the frontend.
- Google flow cookie `__Host-myapp-google` → `__Host-frtech-google`, Data Protection application name `FrTech.Identity` (invalidates only Google sign-ins in progress at the moment of deployment).

- **New sign-in alert (ARCHITECTURE § 3.2 D-U10).** Identity issues the essential `browser_id` cookie with HttpOnly, Secure, SameSite=Lax and `Path=/Identity`. It stores the SHA-256 hash per account, with a unique key and account deletion cascade. The cookie only controls browser recognition and grants no access. The alert goes only to the verified address of the account at send time (Mailer asks Identity right before sending and drops it if the account is gone, unverified or has another address). The very first sign-in of an account is silent (its browser is saved, no alert, no slot of the limit; the durable `LastSignInAt` marker is never cleared by forgetting browsers, so forgotten browsers can alert again after a password reset). The account gets at most three alerts an hour, enforced by one atomic SQL upsert in the sign-in transaction, whatever the cookie or IP, so a sign-in flood cannot mail-bomb the owner. Password reset and "sign out everywhere" forget the previous browser records (the browser of an ongoing session is kept by revoke-others and change-password). A fully verified reset records only its current browser, with a new identifier set after commit. D-S3 scopes password, e-mail-code, two-factor and settings counters independently. A registered browser can use its own counters for that account, while unrecognized values share the address counters. The e-mail code itself still has five total attempts. The links must match the trusted application origin and the exact paths `/app/settings/security` and `/forgot-password` (checked at startup; http only on loopback). The sessions endpoints sit behind the signed-in policy and only act on the caller's own sessions (a foreign session id is a 404 and stays untouched; unit tests and a live Gateway check). The message carries no session identifier or session revocation link. Accepted risk: after an SMTP acceptance followed by a consumer crash, a second copy with the same `Message-ID` can be delivered.

- **A1 Google sign-in with 2FA.** An account with 2FA gets a 5-minute challenge, never a session, before the second step; the same counter as for the password; the challenge leaves the `/login` address at once.
- **A2 Reset with 2FA.** The reset link alone does not change a password of an account with 2FA: the second step is required, a wrong attempt is counted even when the reset rolls back, two parallel resets give one. The reset and set-password tokens travel in the URL fragment (`#token=`), not in the query.
- **D1 Switch-off of 2FA after a delay (flag, off by default).** Floors of 72 h / 7 days checked at startup; mailbox proof, reminders and a "To nie ja" link in every mail; the executor switches off only a day after the final reminder (N1), skips a failing account, and with the flag on the service does not start without both link pages.

### 2.6 Notification ✅
`CtaUrl`: on Linux `Uri.TryCreate("/app/x", Absolute)` yields `file:///app/x`, so the link in an e-mail could be `file://`. Now only `https` is accepted as absolute; paths are built from the application address.

### 2.7 Checked, no issues 🟢
CSV export neutralizes formulas (`=`, `+`, `-`, `@`); e-mails: values in Handlebars are escaped; OAuth: `state` + PKCE, single use, `returnTo` from an allow-list; codes and tokens from `RandomNumberGenerator`; refresh tokens and action tokens stored only as SHA-256; the notification SSE endpoint checks the cookie and the access stamp; password reset revokes sessions; `Logout` is a `POST`; cookies `HttpOnly`/`Secure`/`SameSite=Lax`; nginx logs without URI and query.

### 2.8 Accepted / pending decision 🟡
- `SignUp` returns the same result for every well-formed address at the same limit state. It queues a request without consulting accounts. Only the mailbox receives the resulting notice or registration link.
- Content of guest photos is not scanned (variant A, the file goes straight to Drive); the signature is checked after upload.
- `FakeStorage` (`Development` only) does not sanitize `sessionId` in the file path; outside `Development` a service with `useFake` does not start.
- A full CSP policy for the application (scripts, styles) is not set; only `frame-ancestors`/`object-src`/`base-uri`. A full one requires checking Angular (inline styles), GSAP and Google.

## 3. Frontend: findings and fixes

- ✅ **XSS in the admin dialog:** `AdminConfirm` passed a description with the user's name and e-mail to `zDescription`, rendered via `[innerHTML]`. Angular's sanitizer strips scripts but lets `<img>`, links and styles through (phishing in the admin panel). Now `escapeHtml` + test.
- ✅ **Form validation** matching the backend: e-mail ≤ 254, password 8–128 with a digit (sign-up, reset), Drive folder name 1–80 without `/ \ : * ? " < > |` (new PL/EN messages).
- 🟢 Other: `bypassSecurityTrust*` only for the chart SVG from the generator; Zod schemas on every API response; the upload session URL only in memory, `credentials: omit`; guards on every route (navigation), permissions enforced by the backend; no tokens in `localStorage`.
- ✅ nginx: CSP `frame-ancestors`, log format `frtech_safe`, removed the `/Mailer` route (the Mailer has no API).

## 4. Architectural recommendations 🔧

Not done in this audit (larger changes, worth planning):

1. **Configuration validation at startup.** `GetOptions` binds sections without checking. `ValidateDataAnnotations().ValidateOnStart()` + the rule "internal key ≠ external key, ≥ 32 bytes". A missing section would end in a startup error instead of `null` at runtime.
2. **Health checks** (`/health/ready` with Postgres, RabbitMQ, Redis) in every service and `healthcheck` in compose; today health = "the container is alive".
3. **Commands instead of queries for changes.** Several mutations (e.g. `SaveDashboardLayout`) go through `IQueryHandler` because they return a result. Better: `ICommandHandler<TCommand, TResult>`: a clear CQRS split and the option of a shared transaction/outbox for commands.
4. **PhotoDrop: split the use-case files.** `UseCases/Events.cs` (~550 lines) and `Guest.cs` (~570) each contain a dozen or so handlers; the other services have one file per use case and constructor injection in the controller instead of `[FromServices]` per action.
5. **Registration validation.** `SignUpValidator` only checks the submitted fields. The unique database index protects account creation after mailbox proof.
6. **Distributed rate limiter** (Redis) with more than one Gateway instance.
7. **Remove the dead TrashTracker project** from `microservices/` (it has no route and is not deployed).
8. **Account enumeration on sign-up** (§ 2.8).
9. **Full CSP** (§ 2.8) and violation reporting.

## 5. Earlier review (before 2026-12-07)

| Finding | Change | To verify in production |
| --- | --- | --- |
| Secrets could end up in image layers and the CI cache | publishing with settings from the repo, `deploy/` outside the Docker context, SHA tag | rotate the values from old builds |
| nginx logs with URI and parameters (callbacks, links) | format without URI, arguments and headers | the same in the external proxy/CDN |
| Cross-site cookies, `GET` logout | `SameSite=Lax`, `POST`, admin bootstrap only for a confirmed address | canonical origin, empty `CookieSettingsConfiguration.Domain`, Capacitor separately |
| AutoMapper with vulnerabilities | removed | dependency audit after updates |
| Opportunistic SMTP | SSL/TLS on 465, STARTTLS on the others | test with a real server |
| Shared PostgreSQL user | instructions for per-database roles, binds on loopback | roles, no access between databases, a restore drill from backup |

## 6. Verification

- `dotnet build` + `dotnet test`: 333/333 (new project `MyApp.Gateway.Tests.Unit`, new tests for PIN, Drive queries, e-mail links, password limits).
- `npm run check` in the frontend: format, lint, tests, build, typecheck, dependency-cruiser, Knip – exit 0.
- `deploy/local` rebuilt (all images, including tests and e2e in the `web` image), health OK, Google `Available` = `true`, live tests from § 2.1–2.3, no `fail`/`crit` in the logs.
- To verify in the real environment: real OAuth, SMTP, PostgreSQL roles, the proxy in front of nginx (XFF), backups.

## 7. PhotoDrop threat model

Kept from the PhotoDrop specification (verified 2026-12-06). The organizer's requirements: FR-TECH reaches only its own files on Drive, keeps no copies of photos, holds the access only while the event runs, and the organizer knows the connection works before sharing the code.

| Threat | Protection |
|---|---|
| Guessing event codes | 10 characters of Crockford base32 (≈ 2^50) from `RandomNumberGenerator`, a per-IP limit on unknown codes, optional PIN, "new link" (`rotate-code`) |
| Intercepted upload session URL | valid for one file of the declared size and type in the event folder, at most a week (Google's limit); HTTPS only, never logged or stored; checked after `complete` (size, type, parent) |
| Flooding the organizer's Drive | per-device limit, per-event hourly limit, file size limit, auto-close; the organizer can close the event and delete files |
| Malicious file with a fake type | type allowlist, type and signature checked after the upload; the content is not scanned (accepted limitation of direct upload, D1); photos are never shown publicly by us, so no XSS on our side |
| CSRF / OAuth connection hijacking | `state` + PKCE, `state` bound to the user, single use, 10 min; `returnTo` only from a path allowlist |
| PhotoDrop database leak | refresh tokens encrypted with a key kept outside the database (`PHOTODROP_SETTINGS`, `KeyId` rotation), never in responses, logs or the browser; no photo content; minimum guest data; separate database user |
| Reading someone else's events | every query filtered by the owner from the JWT; someone else's id → 404, not 403 |
| PIN abuse | PBKDF2-SHA256 (100k iterations, salt), lockout after wrong attempts, `pinToken` HMAC bound to the event and the device |
| Guest privacy (GDPR) | no accounts or e-mails, name optional, IP only in limiter counters (TTL), deletion with the event; notice at upload with links to the terms and the privacy policy (the organizer is the data controller, FR-TECH the processor) |
| Location in photos (EXIF GPS) | kept, like any file upload (D2); removing it would need upload through the server or processing in the browser |
| Workspace accounts with the app blocked | a clear message on `admin_policy_enforced` / `access_denied` |
| Access left behind | per-event connection, token deleted after closing + 30 min, unused wizard connections deleted after 24 h; the organizer can also revoke it in the Google account; a revoked grant is noticed at the next refresh (`invalid_grant`) |
