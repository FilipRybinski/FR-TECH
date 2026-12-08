# FR-TECH (repo MyApp): how the application works

As of 2026-12-07. The single place with the current description of the system: what is in the product, how the session, permissions, modules and security work, and the decisions that still apply. Endpoint details: `.claude/notes/HANDOFF.md` and the service's Swagger (`Development` only). The completed specifications this comes from (code refers to them by name, e.g. "DASHBOARD-AND-PHOTO-DROP § 2.2", "ADMIN-PANEL D2", "D-S1"): [archive/](archive/).

## 1. Product scope

| Area | Included | Deliberately not included |
|---|---|---|
| Public pages | `/` (landing), `/cv`, `/terms` (terms of service, `#privacy`, `#cookies`), cookie banner | the "Wyślij pomysł" form and the `/cv` contact form only show a message (deferred, awaiting a decision) |
| Account | sign-up (first name, last name, e-mail, password 8–128 with a digit, consent), e-mail confirmation, password reset, sign-in with password and Google, "Zapamiętaj mnie", preferences (theme, language, e-mails), unsubscribe `/unsubscribe` | self-service account deletion (on request by e-mail), password change from the profile |
| Panel `/app` | **"Pulpit"** (tiles), **"Zbiórka zdjęć"** (PhotoDrop), **"Administracja"** (Administrator role + `management` flag) | the Projects, Messages, Calendar, Files and Settings modules (removed 2026-12-06) |
| Bell | application updates and administrator announcements (public and to selected users), live over SignalR, notification e-mails | user → user messages |
| Guest page | `/e/:code`: photo upload without an account, optional PIN and name | the application bell and navbar |

A new feature is added to this table and to the module registry (`APP_MODULES` in the frontend, `ModuleKeys` in Identity), not as an empty template.

## 2. Services

| Service | Role | Database |
|---|---|---|
| Gateway | YARP, the only entry point from outside: CORS (exact origins), per-IP limits, blocking of `*/internal/*`, cache of public responses (Redis) | – |
| Identity | accounts, session (JWT + refresh token), Google sign-in, preferences, dashboard, user administration, audit | `FrTechIdentity` |
| ActionTokens | one-time/time-limited action tokens (e-mail confirmation, reset, unsubscribe); internal only | `FrTechActionTokens` |
| Mailer | sends e-mails only via RabbitMQ (Handlebars templates PL/EN, MailKit; dev: `.eml` in a directory) | `FrTechMailer` (outbox/inbox) |
| Notification | bell (REST + hub `/Notification/hub`), admin announcements and sends, notification e-mails | `FrTechNotification` |
| PhotoDrop | Photo collection: events, Google Drive connection per event, guest page | `FrTechPhotoDrop` |
| FeatureFlags | global flags from configuration: `dashboard`, `management`, `photoDrop` | – |

Every service: Api / Application / Core / Infrastructure layers, its own CQRS (`ICommandHandler`, `IQueryHandler`, Scrutor), FluentValidation through the shared `ValidationFilter`, errors `{ code, reason[, errors] }` in PL/EN based on `Accept-Language`. Code rules: the `backend-architecture` skill.

Browser traffic: `web` (nginx, same origin) → Gateway → service. Calls between services: HTTP to internal addresses from `RoutesConfiguration` (JWT of the `Internal` policy) or RabbitMQ/MassTransit with EF outbox/inbox.

## 3. Session and permissions

- **Access token**: JWT in the `token` cookie (HttpOnly, Secure, SameSite=Lax), 15 min (D-S1). Claims: id, role, `denied_module` (one per revoked module), `access_stamp`.
- **Refresh token**: the `refresh_token` cookie (`Path=/Identity`), only its SHA-256 is stored in the database. Without "Zapamiętaj mnie": a session cookie and 24 h; with it, 30 days sliding, hard limit 90 days. Rotation on every refresh; a family (`FamilyId`) = one sign-in on one device; reusing a replaced token after the 30 s grace period revokes the family. Password reset, account block and account deletion revoke all sessions.
- **Sign-in limit** (D-S3): 5 failed attempts in 15 min per address (also a non-existent one) → 5 min lockout (429 `TOO_MANY_ATTEMPTS`). Independently, Gateway: 20 sign-in attempts/min/IP.
- **Immediate access revocation** (ADMIN-PANEL D2): a change of role or modules, a block or a deletion publishes `UserAccessChanged` (RabbitMQ); every service with the `External` policy keeps a stamp registry (`AccessStampRegistry`, one queue per instance) and rejects older tokens (401). On 401 the frontend calls `IsAuthorized` once (it issues a new token) and retries the request.
- **Roles** (D1): `User`, `Administrator`. The first admin comes from `AdministrationConfiguration.BootstrapAdministratorEmails` (confirmed address only). You cannot change the role of, block or delete yourself or the last administrator.
- **Internal token**: a separate key (`InternalAuthorizationConfiguration`), short-lived, with the `token_use=internal` claim, which the `Internal` policy requires. `internal/` endpoints are not reachable through the Gateway.
- **Google sign-in**: state + PKCE in the protected `__Host-frtech-google` cookie (Data Protection, 10 min). A Google account is bound to one FR-TECH account (`GoogleSubject`); addresses outside Gmail/Workspace do not create or link an account automatically.

Account settings are available at `/app/settings` in the "Profil", "Bezpieczeństwo" and "Konto" tabs. Identity handles an address change with e-mail confirmation, password, TOTP, one-time backup codes, disconnecting Google and active sessions. The TOTP secret is encrypted with Data Protection, with keys stored in the Identity database. Revoking a session removes the ability to renew the token family and publishes `UserAccessChanged` after the `AccessStamp` change.

Deactivation and pending deletion block current sessions. Identity publishes `UserAccountSuspended`, and PhotoDrop hides the guest pages of a suspended organizer until reactivation. Deleting your own account has a 30-day restore period.

## 4. Dashboard

- Tile layout on the account: `GET/PUT /Identity/Dashboard`, grid of 4 columns on desktop / 2 on mobile, `h` 1–3, max 12 tiles, optimistic versioning (409 `DASHBOARD_CONFLICT`). Module tiles: `photo-drop`, `admin`.
- Custom grid on CSS grid + Angular CDK (PULPIT D7), a copy of the layout in `localStorage` (`fr-dashboard:{userId}`, functional cookie category).

## 5. Photo collection (PhotoDrop)

- **Separate service and database** (a lot of anonymous traffic, encrypted Google tokens: the most sensitive data). In production, a separate database user with access to this database only (PULPIT D3).
- **Event lifecycle:** `active` → `closed` (manually or at `closesAt`) → `archived`; `reopen` requires a new, tested connection. The Drive connection is **per event**: from the wizard (`PendingConnection`, 24 h) it moves to the event (`EventStorage`); after closing + 30 min the token is deleted and revoked. A connection test is mandatory before the event is created; a health check runs once a day.
- **Drive access:** only `drive.file` (files and folders created by FR-TECH), folder `FR-TECH Zbiórki/{nazwa}`; a broader scope → `SCOPE_MISMATCH`. Refresh token AES-256-GCM with `KeyId` (rotation), access token ≤ 55 min in Redis.
- **Guest upload (PULPIT D1, variant A):** the browser sends the file straight to Google with a resumable session (session URL only in client memory, `credentials: omit`, not logged). After `complete` the server checks the size, type (file signature) and folder; a non-matching file is deleted (422 `UPLOAD_REJECTED`). We do not store photos ourselves; thumbnails and the cover are streamed from the cloud and served only as raster images.
- **Guest protection:** a 10-character Crockford base32 code (~2^50, CSPRNG), limits per IP (reads 60/min, uploads 120/min, unknown codes 20/min), per event (2000/h) and per device (`perDeviceLimit`). PIN: PBKDF2-SHA256 100k, 5 wrong attempts per device and 30 per IP within an event → 15 min lockout, `pinToken` HMAC bound to the event and the device, 12 h. Client IP from `X-Forwarded-For` set by the Gateway (only private networks are trusted).
- **Guest data:** no accounts or e-mails, name optional, IP only in limit counters (TTL). Guest data stays until the event is deleted (D6). EXIF/GPS stays in the file (D2). Videos disabled by default, ≤ 500 MB (D4). Guest page without the bell (D8).
- **Background jobs** with `pg_try_advisory_lock` (single instance): auto-closing, batched notifications (once an hour per event), cleanup of `pending` uploads > 24 h, deletion of tokens after closing, deletion of unused connections, health check.
- Google configuration locally and in production: [CLOUD-SETUP.md](CLOUD-SETUP.md).

## 6. Administration

- Panel `/app/admin`: user list with filters and CSV (formulas neutralized), details with audit, manual account confirmation, resending the confirmation, role, modules per person, block (until a date or indefinitely, with an optionally visible reason), soft delete with 30-day retention and restore (D3), bulk actions (up to 100).
- Announcements: public announcements (`update`/`admin`, with expiry and withdrawal) and sends to selected users (up to 500), optionally with an e-mail; a list of sent items with statuses.
- E-mails to the user about a block, an unblock and a role change (D4).

## 7. E-mails and action tokens

- Identity publishes `SendAccountEmail` (outbox); a background consumer issues a token in ActionTokens and sends a command to the Mailer. The API response does not wait for the Mailer; 1 min cooldown per account. `ConfirmEmail` and `ResetPassword`: the change and the token consumption happen in one transaction.
- Unsubscribe: `POST /Identity/Unsubscribe { token }` (not GET, because link scanners open GET links); a reusable token valid for 60 days.
- E-mail templates are a copy from the design (`frontend/.fr-tech-design/emails` → `Mailer.Infrastructure/Mailbox/Templates`), values are inserted with HTML escaping.

## 8. Frontend

Nx + Angular 22 (zoneless, signals, Signal Forms), TanStack Query, NgRx SignalStore, Zod Mini (contracts and forms, limits as in the backend), Transloco, zard/ui + Tailwind 4. Every route has a guard (`publicGuard`, `guestGuard`, `authGuard`, `featureGuard`). A signed-in user is always sent from `/`, `/login`, `/register` to `/app/dashboard`. Flags are fetched at startup together with the session; no backend = `dashboard` enabled, the rest disabled. Every new key in the browser = a row in the cookie table (`legal-content.ts`). Details: `frontend/AGENTS.md`.

## 9. Infrastructure

- Locally: `deploy/local` (Postgres 17, RabbitMQ 4, Redis 8, profile `apps` with `fr-tech/*:local` images, web on :8080, Gateway on :5080). Rider (variant A) and Docker (variant B) use the same `FrTech*` databases; do not run both at once. [LOCAL-SETUP.md](../LOCAL-SETUP.md).
- Production: images from GHCR (workflow "Publish Services" on `prod`), Portainer + Watchtower, configuration mounted from the host. [PRODUCTION-DEPLOYMENT.md](PRODUCTION-DEPLOYMENT.md).
- Security and the improvement plan: [SECURITY-AUDIT.md](SECURITY-AUDIT.md).
