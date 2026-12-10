# FR-TECH (repo MyApp): how the application works

As of 2026-12-09. The single place with the current description of the system: what is in the product, how the session, permissions, modules and security work, and the decisions that still apply, with the reason where the code cannot show it. Code cites it by section ("ARCHITECTURE § 3.2 D-U5"); decision ids (D-U…, D-S…, D1…) come from the feature specifications, which were removed on 2026-12-09 after implementation (git history before that date, `docs/archive/`). Endpoint shapes: the service's OpenAPI ([API-CONTRACTS.md](API-CONTRACTS.md)); the C# records are the source of truth.

## 1. Product scope

| Area | Included | Deliberately not included |
|---|---|---|
| Public pages | `/` (landing), `/cv`, `/terms` (terms of service, `#privacy`, `#cookies`), cookie banner | the "Wyślij pomysł" form and the `/cv` contact form only show a message (deferred, awaiting a decision) |
| Account | sign-up (first name, last name, e-mail, password 8–128 with a digit, consent), e-mail confirmation, password reset, sign-in with password and Google, "Zapamiętaj mnie", preferences (theme, language, text size, e-mails), account settings (§ 3.2), unsubscribe `/unsubscribe` | profile picture, passkeys, 2FA by SMS/e-mail, data export |
| Panel `/app` | **"Pulpit"** (tiles), **"Zbiórka zdjęć"** (PhotoDrop), **"Administracja"** (Administrator role + `management` flag) | the Projects, Messages, Calendar, Files and Settings modules (removed 2026-12-06: the panel must not suggest features that do not exist) |
| Bell | application updates and administrator announcements (public and to selected users), live over server-sent events (SSE), notification e-mails | user → user messages (removed 2026-12-06 with their data, migration `RemoveUserMessages`); the "messages" tab key stays and means "from the administrator" |
| Guest page | `/e/:code`: photo upload without an account, optional PIN and name | the application bell and navbar (D8: a one-time page) |

A new feature is added to this table and to the module registry (`APP_MODULES` in the frontend, `ModuleKeys` in Identity), not as an empty template.

## 2. Services

| Service | Role | Database |
|---|---|---|
| Gateway | YARP, the only entry point from outside: CORS (exact origins), per-IP limits, blocking of `*/internal/*`, cache of public responses (Redis) | – |
| Identity | accounts, session (JWT + refresh token), Google sign-in, preferences, account settings, dashboard, user administration, audit | `FrTechIdentity` |
| ActionTokens | one-time/time-limited action tokens (e-mail confirmation, reset, unsubscribe, e-mail change, account actions); internal only | `FrTechActionTokens` |
| Mailer | consumes RabbitMQ send commands; Handlebars templates PL/EN, MailKit; dev: `.eml` in a directory; receives signed Mailgun delivery webhooks and serves delivery history to administrators | `FrTechMailer` (outbox/inbox, delivery events) |
| Notification | bell (REST + SSE at `/Notification/hub`), admin announcements and sends, notification e-mails | `FrTechNotification` |
| PhotoDrop | Photo collection: events, Google Drive connection per event, guest page | `FrTechPhotoDrop` |
| FeatureFlags | global flags from configuration: `dashboard`, `management`, `photoDrop` | – |

Every service: Api / Application / Core / Infrastructure layers, its own CQRS (`ICommandHandler`, `IQueryHandler`, Scrutor), FluentValidation through the shared `ValidationFilter`, errors `{ code, reason[, errors] }` in PL/EN based on `Accept-Language`. Code rules: the `backend-architecture` skill.

Browser traffic: `web` (nginx, same origin) → Gateway → service. Synchronous calls between services use gRPC with Protobuf over HTTP/2 and the `Internal` JWT policy. `InternalGrpcConfiguration` supplies the direct addresses of Identity and ActionTokens. Clients reuse connections, propagate cancellation, and set a ten-second deadline. RabbitMQ/MassTransit with EF outbox/inbox carries asynchronous messages.

## 3. Session and permissions

- **Access token**: JWT in the `token` cookie (HttpOnly, Secure, SameSite=Lax), 15 min (D-S1). Claims: id, role, `denied_module` (one per revoked module), `access_stamp`, `session_id`.
- **Refresh token**: the `refresh_token` cookie (`Path=/Identity`), only its SHA-256 is stored in the database. Without "Zapamiętaj mnie": a session cookie and 24 h; with it, 30 days sliding, hard limit 90 days. Rotation on every refresh; a family (`FamilyId`) = one sign-in on one device; reusing a replaced token after the 30 s grace period revokes the family. Password reset, account block and account deletion revoke all sessions. Details: § 3.1.
- **Sign-in limit** (D-S3): 5 failed attempts in 15 min per address (also a non-existent one) → 5 min lockout (429 `TOO_MANY_ATTEMPTS`). Independently, Gateway: 20 sign-in attempts/min/IP.
- **Immediate access revocation** (D2): a change of role or modules, a block or a deletion publishes `UserAccessChanged` (RabbitMQ); every service with the `External` policy keeps a stamp registry (`AccessStampRegistry`, one queue per instance) and rejects older tokens (401). On 401 the frontend calls `IsAuthorized` once (it issues a new token) and retries the request.
- **Roles** (D1): `User`, `Administrator`. The first admin comes from `AdministrationConfiguration.BootstrapAdministratorEmails` (confirmed address only). You cannot change the role of, block or delete yourself (`CANNOT_MODIFY_YOURSELF`) or the last administrator (`LAST_ADMINISTRATOR`).
- **Internal token**: a separate key (`InternalAuthorizationConfiguration`), short-lived, with the `token_use=internal` claim, which the `Internal` policy requires. `internal/` endpoints are not reachable through the Gateway.
- **Google sign-in**: state + PKCE in the protected `__Host-frtech-google` cookie (Data Protection, 10 min). A Google account is bound to one FR-TECH account (`GoogleSubject`); addresses outside Gmail/Workspace do not create or link an account automatically.

Account settings are available at `/app/settings` in the "Profil", "Bezpieczeństwo" and "Konto" tabs (§ 3.2). Identity handles an address change with e-mail confirmation, password, TOTP, one-time backup codes, disconnecting Google and active sessions. The TOTP secret is encrypted with Data Protection, with keys stored in the Identity database. Revoking a session removes the ability to renew the token family and publishes `UserAccessChanged` after the `AccessStamp` change.

Deactivation and pending deletion block current sessions. Identity publishes `UserAccountSuspended`, and PhotoDrop hides the guest pages of a suspended organizer until reactivation. Deleting your own account has a 30-day restore period.

### 3.1 Session renewal and the sign-in limit (D-S1, D-S3)

- Refresh token: 32 random bytes (base64url). `POST /Identity/Refresh` (anonymous, reads the cookie) rotates it; `IsAuthorized` renews silently when the access token expired; `Logout` works with an expired access token and revokes the family. Every renewal reads the account again: deleted → 401 and both cookies cleared, blocked → 403 `ACCOUNT_BLOCKED`, role and modules always current.
- **Grace period 30 s**: parallel tabs and requests race on rotation; a replaced token used within 30 s gets a new access token without a new refresh token (the browser already holds the newer one). Later reuse = theft → the whole family is revoked.
- Backend and frontend shipped together (D-S4): an old frontend with a 15 min token would get a 401 every 15 min.
- **Sign-in limit**: the counter is per **normalized e-mail**, also for addresses without an account (otherwise the lockout would reveal that the account exists), in the `SignInAttempts` table (works with many instances). During the lockout the password is not checked at all (429 + `Retry-After`). A correct password on an unconfirmed or blocked account is not a failed attempt. Wrong passwords and 2FA codes in the account settings dialogs count towards the same limit.
- **Accepted trade-off**: someone who knows the address can keep that account's password sign-in locked (5 min at a time); password reset and renewal with the refresh token keep working. A per-IP limit outside the Gateway only if the need arises.

### 3.2 Account settings (D-U1 … D-U10)

- **D-U1 Account without a password** (created through Google): `HasPassword = false`. Changing a password requires the current one (OWASP ASVS 2.1.5: otherwise a hijacked session takes over the account), so such an account sets its password through an e-mailed link to `/reset-password` (the reset token and page, 60 min, single use, its own e-mail). Actions that need a password (e-mail change, 2FA, unlinking Google) are refused with `PASSWORD_REQUIRED`; deactivation and deletion are confirmed by an e-mailed link instead (D-U8). `HasPassword` only drives the UI and those actions: an account that already had a password and was linked to Google may show "Ustaw hasło" until its first password sign-in sets the flag.
- **D-U2 Personal data**: first name and surname with the sign-up rules (shared `PersonName`: required, ≤ 50, no control characters), no password needed, saved with a button (not autosave).
- **D-U3 E-mail change**: new address + current password → confirmation link to the **new** address (24 h) and a warning e-mail to the old one. The account keeps the old address until confirmation (`PendingEmail`, resend / cancel). Confirmation (`/confirm-email-change`, no sign-in) changes the address, signs out all sessions and informs the old address. Address taken → `EMAIL_TAKEN` (also at confirmation). The Google link stays (Google links by `sub`, not e-mail).
- **D-U4 Password change**: current + new (sign-up rules); other sessions are signed out, the current one stays; e-mail "Hasło zostało zmienione". New = current → `PASSWORD_UNCHANGED`.
- **D-U5 Two-step verification (TOTP, RFC 6238)**: 6 digits, 30 s, SHA-1, ±1 step, a code works once. Enabling: password → QR (`otpauth://`, drawn by the frontend) → code → **10 recovery codes** shown once (stored as hashes, single use). Password sign-in with 2FA returns `TWO_FACTOR_REQUIRED` + a challenge (5 min, 5 attempts) and sets no cookies; "Zapamiętaj mnie" carries over. **Google sign-in, the set-password link and a password reset skip 2FA** (Google protects the first; the others prove mailbox access). Disabling needs password + code; new recovery codes need the password and void the old ones. The administrator never sees the secret and can only disable 2FA (lost phone and codes, identity checked outside the app), recorded in the audit.
- **D-U6 Google account**: link / unlink in Security; unlinking needs the password and is impossible without one (the user would lose access).
- **D-U7 Active sessions**: a session = a refresh token family; browser, OS and device parsed on the backend, partly masked IP, sign-in method, last activity. Revoking invalidates the family, changes `AccessStamp` and publishes `UserAccessChanged`; the current session cannot be revoked from the list. Ended sessions are deleted 30 days after their end.
- **D-U8 Deactivation and deletion**: deactivation has no end date; deletion waits **30 days** (as deletion by an admin, D3) and behaves like deactivation meanwhile, then `DeletedAccountsPurgeService` deletes the account and publishes the deletion. Both sign out every session, stop notification e-mails and close the user's guest pages (`UserAccountSuspended`). **Signing in restores** the account, but only through an explicit "Aktywuj konto" / "Przywróć konto" after password (+ 2FA) or Google (`ACCOUNT_DEACTIVATED` / `ACCOUNT_PENDING_DELETION` + a 5 min reactivation ticket, no cookies). Confirmation: password, or an e-mailed link for an account without one; deletion also needs the word `USUŃ` / `DELETE`. The last administrator cannot do either. Deletion by an admin is irreversible for the user; the admin panel tells the two apart.
- **D-U9 Text size**: `textScale` `sm` / `md` / `lg` / `xl` = 90 / 100 / 112.5 / 125 % of the root font size (the layout is in `rem`), default `md`; a guest keeps it in `localStorage`.
- **D-U10 E-mails**: every security event of the account sends an e-mail (password set link, password changed, e-mail change requested / confirm / changed, 2FA on / off, deactivated, deletion scheduled, deleted, account action link). Each contains "Jeśli to nie Ty, zresetuj hasło" with a link to `/forgot-password`.
- **Validation** is the same on both sides (backend FluentValidation is the check, the frontend form only mirrors it, errors mapped to fields by `code`): e-mail ≤ 254 and different from the current one (case-insensitive), current password ≤ 1024, new password 8–128 with a digit, 2FA code exactly 6 digits (spaces removed), recovery code `xxxx-xxxx`, tokens and tickets ≤ 512. The 2FA setup wizard expires after 10 min (`TWO_FACTOR_SETUP_EXPIRED`). Gateway per-IP limits on these endpoints: `RateLimitingConfiguration`.

## 4. Dashboard

- Tile layout on the account: `GET/PUT /Identity/Dashboard`, grid of 4 columns on desktop / 2 on mobile, `h` 1–3, max 12 tiles, optimistic versioning (409 `DASHBOARD_CONFLICT`). Module tiles: `photo-drop`, `admin`.
- **Why Identity**: the layout is a UI setting of one account with the account's life cycle (deleted with it, like preferences); a service for one table would be overkill. It is a separate resource read only by the dashboard, not part of `IdentityDto`, so the sign-in response stays small.
- **Module registry**: `APP_MODULES` (frontend) / `ModuleKeys` (Identity) is the single list for the sidebar, tiles, guards and the admin panel. A module is visible when its flag is on, it is not in the user's `deniedModules` and the role allows it. Dashboard and Preferences are not modules and cannot be pinned.
- Rules: each module at most once; empty cells allowed; no overlapping (`TILES_OVERLAP`); a new tile goes to the first free cell (top, then left); moved or resized tiles win and the others cascade down. `mobile: null` = derived from desktop (order by y, x; `w = min(w, 2)`); the first change on a phone saves it explicitly.
- A module the user lost access to **disappears from the dashboard but stays in the saved layout** and comes back in the same place when access returns. The backend does not check module access on the layout.
- Custom grid on CSS grid + Angular CDK (D7: no grid library), not `cdkDropList` (a 1D list, not a 2D grid). Every drag and resize also exists in the tile's ⋯ menu (WCAG 2.5.7) with an `aria-live` message. Saving is optimistic with a 600 ms debounce; on 409 the fresh layout wins with a warning. A copy of the layout in `localStorage` (`fr-dashboard:{userId}`, functional cookie category) renders the dashboard at startup and offline.
- Tile data: each module tile fetches its own summary (`GET /PhotoDrop/summary`, admin counters), so one failing tile does not break the dashboard (it shows its description without a snackbar).

## 5. Photo collection (PhotoDrop)

- **Separate service and database** (a lot of anonymous traffic, encrypted Google tokens: the most sensitive data). In production, a separate database user with access to this database only (D3). No synchronous call to other services on the guest path: the organizer's access comes from the JWT claims and the flag.
- **Event lifecycle:** `active` → `closed` (manually or at `closesAt`) → `archived`; `reopen` requires a new, tested connection and keeps the same code (a past `closesAt` must be changed: `CLOSES_AT_IN_PAST`). The Drive connection is **per event**: from the wizard (`PendingConnection`, 24 h) it moves to the event (`EventStorage`); after closing + 30 min (uploads already started may finish) the token is deleted and revoked. A connection test is mandatory before the event is created (`CONNECTION_NOT_TESTED`) and uses the same path as a guest upload; a health check runs once a day. Closed events show no thumbnails (no access any more), only a link to the folder. "New link" (`rotate-code`) kills the old code at once (posters must be reprinted). Lost Drive access → `EventStorage.Status = error`, guests get 503 `STORAGE_UNAVAILABLE`, the organizer a banner and one bell notification.
- **Drive access:** only `drive.file` (files and folders created by FR-TECH, no Picker), folder `FR-TECH Zbiórki/{nazwa}`; a broader scope → `SCOPE_MISMATCH`. Refresh token AES-256-GCM with `KeyId` (rotation), access token ≤ 55 min in Redis. **Revoke caveat**: Google's revoke ends the whole grant of the account, so the token is always deleted on our side but revoked at Google only when no other active event of the owner uses the same Google account.
- **Guest upload (D1, variant A):** the browser sends the file straight to Google with a resumable session (session URL only in client memory, `credentials: omit`, not logged or stored). After `complete` the server finds the file by its `appProperties` (it does not trust an id from the client) and checks the size, type (file signature) and folder; a non-matching file is deleted (422 `UPLOAD_REJECTED`). Drive file names are generated (date, guest name, number); only the extension comes from the guest. We do not store photos ourselves; thumbnails (`private, no-store`) and the cover (`public, max-age=300`, active events only) are streamed from the cloud and served only as raster images. The service worker must not cache the PhotoDrop API or `googleapis.com`.
- **Guest protection:** a 10-character Crockford base32 code (~2^50, CSPRNG), limits per IP (reads 60/min, uploads 120/min, unknown codes 20/min), per event (2000/h) and per device (`perDeviceLimit`). PIN: PBKDF2-SHA256 100k, 5 wrong attempts per device and 30 per IP within an event → 15 min lockout, `pinToken` HMAC bound to the event and the device, 12 h. Client IP from `X-Forwarded-For` set by the Gateway (only private networks are trusted). Threat model: [SECURITY-AUDIT.md](SECURITY-AUDIT.md) § 7.
- **Guest data:** no accounts or e-mails, name optional, IP only in limit counters (TTL); upload session URLs and user agents are never stored. Guest data stays until the event is deleted (D6); deleting an event is a hard delete (the folder and photos stay on Drive). EXIF/GPS stays in the file (D2). Videos disabled by default, ≤ 500 MB (D4). Guest page without the bell (D8).
- **Guest upload engine** (frontend): a queue in IndexedDB (files stay only on the guest's device until done), 2 files at a time, 8 MiB chunks, exponential backoff, resuming by asking Google for the session state, driven by `online`/`offline` (Background Sync does not work on iOS, hence "Nie zamykaj strony").
- **QR code and poster**: generated by the frontend (`qrcode`, the backend returns only the guest URL), fixed light colours in both themes (the `--print` tokens) so they scan and print the same.
- **Background jobs** with `pg_try_advisory_lock` (single instance): auto-closing, batched notifications (once an hour per event), cleanup of `pending` uploads > 24 h, deletion of tokens after closing, deletion of unused connections, health check.
- Google configuration locally and in production: [CLOUD-SETUP.md](CLOUD-SETUP.md).

## 6. Administration

- **E-mail deliveries** at `/app/admin/email-deliveries`: recent Mailgun delivery events with timestamps and masked recipients. The Gateway exposes `POST /Mailer/webhooks/mailgun` for signed provider events and `GET /Mailer/admin/deliveries` for administrators. The view tracks delivery events from activation onward. A delivered event means the recipient's mail server accepted the message.

- Panel `/app/admin` (D6: `Administrator` role **and** the `management` flag): user list with filters and CSV (D5, formulas neutralized), details with audit, manual account confirmation, resending the confirmation, role, modules per person, block (until a date or indefinitely, with an optionally visible reason; it expires by itself, no job), soft delete with 30-day retention and restore (D3), bulk actions (up to 100, failures reported per person).
- **Module access per person**: a list of **revoked** modules (`deniedModules`), so a new module is available to everyone by default. Effective access = the global flag is on **and** the key is not revoked; the frontend hides, and every module API checks the `denied_module` claim (the frontend is not a security boundary).
- Status `blocked` wins over `pending` (unconfirmed) and over a user's own deactivation. Deleting an account deletes its audit; the trace stays in the server logs. `UserDeleted` consumers are idempotent.
- Announcements: public announcements (`update`/`admin`, with expiry and withdrawal) and sends to selected users (up to 500, one `BatchId` per send), optionally with an e-mail; a list of sent items with statuses.
- E-mails to the user about a block, an unblock and a role change (D4).

## 7. E-mails and action tokens

- Identity publishes `SendAccountEmail` (outbox); a background consumer issues a token in ActionTokens and sends a command to the Mailer. The API response does not wait for the Mailer; 1 min cooldown per account. `ConfirmEmail` and `ResetPassword`: the change and the token consumption happen in one transaction.
- Unsubscribe: `POST /Identity/Unsubscribe { token }` (not GET, because link scanners open GET links); a reusable token valid for 60 days.
- E-mail templates live in `Mailer.Infrastructure/Mailbox/Templates` (rules: `docs/DESIGN.md` § 5), values are inserted with HTML escaping.

## 8. Frontend

Nx + Angular 22 (zoneless, signals, Signal Forms), TanStack Query, NgRx SignalStore, Zod Mini (contracts and forms, limits as in the backend), Transloco, zard/ui + Tailwind 4. Every route has a guard (`publicGuard`, `guestGuard`, `authGuard`, `featureGuard`). A signed-in user is always sent from `/`, `/login`, `/register` to `/app/dashboard`. Flags are fetched at startup together with the session; no backend = `dashboard` enabled, the rest disabled. Every new key in the browser = a row in the cookie table (`legal-content.ts`). Design rules: [DESIGN.md](DESIGN.md). Details: `frontend/AGENTS.md`.

## 9. Infrastructure

- Locally: `deploy/local` (Postgres 17, RabbitMQ 4, Redis 8, profile `apps` with `fr-tech/*:local` images, web on :8080, Gateway on :5080). Rider (variant A) and Docker (variant B) use the same `FrTech*` databases; do not run both at once. [LOCAL-SETUP.md](../LOCAL-SETUP.md).
- Production: images from GHCR (workflow "Publish Services" on `prod`), Portainer + Watchtower, configuration mounted from the host. [PRODUCTION-DEPLOYMENT.md](PRODUCTION-DEPLOYMENT.md).
- Security and the improvement plan: [SECURITY-AUDIT.md](SECURITY-AUDIT.md).
