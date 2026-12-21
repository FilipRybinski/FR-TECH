---
name: security
description: Security rules and review checklist for FR-TECH (OWASP Top 10 mapped to this code) - auth tokens and cookies, internal tokens, access control and IDOR, CORS, CSP and headers, rate limiting, uploads, SSRF in cloud connectors, XSS, injection, secrets, logs, dependencies, Docker. Use when touching auth, permissions, user input, file upload, outgoing HTTP, config or secrets, when reviewing a change for security, or when asked for a security audit.
---

# Security in FR-TECH

The last audit and its open items: `docs/SECURITY-AUDIT.md` (§ 2.8 accepted risks, § 4 recommendations). Read it before a security review; do not re-report what it already lists as accepted.

## Where the controls live

| Area | Place |
| --- | --- |
| Session JWT in an HttpOnly cookie, refresh tokens (SHA-256 only) | `Identity.Infrastructure/Authorization/HttpContextTokenService.cs` |
| Internal service calls: separate key + claim `token_use=internal`, policy `Internal` | `microservices/InternalClient`, `Shared.Infrastructure/Authorization` |
| Gateway: exact-match CORS, rate limiter (per IP, account POSTs), trusted proxies, 404 for `/*/internal/*` | `Gateway.Api/Security/Extensions.cs`, `RateLimitingConfiguration.cs` |
| Headers, CSP (`frame-ancestors`, `object-src`, `base-uri`), safe log format | `frontend/docker/nginx/default.conf.template` |
| Google OAuth: `state` + PKCE, `returnTo` allow-list, `__Host-frtech-google` cookie | `Identity.Api/Controllers/GoogleSignInController.cs` |
| Uploads to the organizer's Drive, PIN limits, content-type allow-list | `microservices/PhotoDrop` |
| Frontend: route guards (navigation only), Zod on every response, `apiErrorInterceptor` | `frontend/libs/auth/data-access`, `libs/shared/util-api-contracts` |

## Rules

- **Access control is enforced in the backend.** Every endpoint has an explicit policy; every query by id also filters by the owner (`UserId` from the token, never from the body or route) - this is the IDOR check. Frontend guards are UX, not security.
- **Input:** FluentValidation for every request (lengths, formats, enums; see `backend-api`), the same limits in the frontend forms. Upper bounds on everything that costs CPU or memory (password ≤ 128/1024, page size, file size).
- **Injection:** EF Core LINQ or parameterised SQL only; never string-built SQL. Escape values put into third-party query languages (Drive `q`: `GoogleDriveProvider.QueryValue`). CSV export neutralises formulas.
- **XSS:** no `[innerHTML]` with user data; `bypassSecurityTrust*` only for content we generate. E-mail templates rely on Handlebars escaping.
- **SSRF / open redirect:** outgoing HTTP only to configured hosts; URLs from users or third parties are never fetched by the server; redirects only to allow-listed paths; links in mails absolute `https` only.
- **Tokens and secrets:** never in code, logs, URLs, `localStorage`, docs, skills or reports. Config secrets come from GitHub secrets / mounted config (`backend-architecture`, Configuration). `deploy/` holds real local secrets and Google client files: do not read or print them unless the task needs it, never copy them.
- **Logs:** no tokens, passwords, codes, full e-mails in bulk, or request bodies of auth endpoints.
- **Errors:** `{ code, reason }` without stack traces or internal names; 404 rather than 403 where existence is secret.
- **Rate limits:** a new public or account endpoint gets a limiter rule in the Gateway or a domain limit; check `TOO_MANY_ATTEMPTS` handling in the frontend.
- **Dependencies and images:** no new package without need; check it is maintained and from the official registry. `npm audit` (frontend) and `dotnet list package --vulnerable` (backend) during reviews. Containers run non-root (`USER $APP_UID`, `nginx-unprivileged`); see `devops`.
- **Browser storage:** a new cookie or storage key gets a row in the cookie policy (`frontend/AGENTS.md`, Rules).

## Review checklist (per change)

1. Who may call it, and is that checked server-side with the owner filter?
2. Every input validated and bounded? Every output encoded for where it goes (HTML, SQL, URL, CSV, mail)?
3. Any new outgoing request, redirect, file write or path built from input?
4. Any secret, token or personal data in code, logs, errors, URLs or fixtures?
5. Tests for the denial cases (other user's id → 404, missing role → 403, too many attempts → 429)?

Report findings as P0 (exploitable now / data loss), P1, P2, P3 with file, evidence and the smallest fix. Never run active attacks against production.
