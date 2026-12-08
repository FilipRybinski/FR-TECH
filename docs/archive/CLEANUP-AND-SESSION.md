# Application cleanup and session renewal (refresh token, "Zapamiętaj mnie")

Status: **agreed 2026-12-06, in progress** (user decisions from the same session; all decisions in § 6 approved, done backend + frontend). The contract applies only after the backend's entry in `HANDOFF.md` → "Contract changes". Statuses: `HANDOFF.md`, rows "Porządki: …" and "Sesja: …".

## 0. What the application does (after the cleanup)

One place that says what is in the product and what is deliberately absent.

| Area | Present | Absent (decision 2026-12-06) |
|---|---|---|
| Panel `/app` | **Dashboard** (tiles), **Photo Drop** ("Zbiórka zdjęć", PhotoDrop, the only module, `docs/archive/DASHBOARD-AND-PHOTO-DROP.md`), **Administration** (Administrator only), Preferences under the gear | the modules Projects, Messages, Calendar, Files, Settings |
| Bell (Notification) | application **updates** and **messages from the administrator** (public and to selected people), live through SignalR, notification e-mails | user → user messages, threads, recipient search |
| Mailer | sending e-mails **only through RabbitMQ** (MassTransit consumers) | HTTP API, Gateway routes |
| Session | short access token + long **refresh token**, "Zapamiętaj mnie" (Remember me) | – |
| Feature flags | `dashboard`, `management` (+ `photoDrop` from PhotoDrop B1) | `finance`, `marketplace` (unused) |
| Forms without an account | "Wyślij pomysł" (Send an idea), contact on `/cv` show only a message | **deferred**, waiting for a decision (remind after tasks) |

New features are added to this table and to the module registry (§ 3), not as empty templates.

---

## 1. Mailer without an HTTP API (backend)

Checked 2026-12-06: no service and no frontend calls `MailerController` (`RoutesConfiguration.MailerRoutes` is not read anywhere in the C# code). Identity and Notification send e-mails through RabbitMQ. Mailer.Api stays as the host of the MassTransit consumers.

| Ticket | What | Where |
|---|---|---|
| M1 | Remove `MailerController`. The handlers `ICommandHandler<ConfirmationEmail \| ResetPasswordEmail \| NotificationEmail>` stay if the consumers call them; otherwise the logic moves into the consumers and the handlers go away. Check whether Mailer.Api still needs the Internal policy and Swagger (the health check stays). | `Mailer.Api/Controllers`, `Mailer.Api/Program.cs` |
| M2 | Remove `MailerRoutes` from `RoutesConfiguration` and the `MailerRoutes` key from `sharedSettings*.json` and `deploy/{local,production}/config/shared/sharedSettings.json`. | `Shared.Core/Configuration/RoutesConfiguration.cs` |
| M3 | Gateway: remove the `Mailer` route and cluster (`Mailer/{**catch-all}`) from `appsettings*.json` and `deploy/*/config/gateway`. | `Gateway.Api` |
| M4 | Documentation: the service table in `backend-architecture`, `backend-messaging`, `deploy/README.md`, STATUS § 2. | skills, notes |

Secrets: `SHARED_SETTINGS` without `MailerRoutes`, `GATEWAY_SETTINGS` without the `Mailer` route. Compatibility: nothing used it, so no impact on the frontend.

---

## 2. Bell with only updates and admin messages (backend + frontend)

Notification types after the change: `update` (an update, always public) and `admin` (from the administrator: a public announcement or a message to selected people). The `user` type goes away.

### Backend (Notification, Mailer)

| Ticket | What |
|---|---|
| N1 | Remove `POST /Notification/messages`: `SendMessage` (command, handler), `SendMessageRequest` + validator, `CannotMessageYourselfException`, `TooManyMessagesException` (if nothing else uses it), the 20/h limit and its index, the `.resx` keys (`CannotMessageYourself`, `Email_Reply`, limit texts) with the hand-maintained `.Designer.cs`. |
| N2 | Domain: `NotificationItem.CreateMessage`, `NotificationType.User`, the columns `SenderId`, `SenderName`, `SenderInitials` (used only by the `user` type; the author of an admin send is in `NotificationBatch`). `NotificationSenderDto` and the `sender` field in `NotificationDto` removed. |
| N3 | Migration `RemoveUserMessages`: deletes notifications of type `User` (with their per-user states), drops the sender columns and the limit index. `Down` restores empty columns (it does not restore the data: note this in the migration). Check `Up`/`Down` on a database with rows (`backend-data`). |
| N4 | The `messages` filter stays as a contract key (compatibility) and now means "only `admin`". Comments in `NotificationFilter` and Swagger. |
| N5 | Mailer + `Mailer.Contracts`: remove `SenderName`, `SenderInitials` from `NotificationEmail`; remove from the `notification.*` templates (PL and `en/`) the branch "X wysłał(a) Ci wiadomość" (X sent you a message) and the "Odpowiedz" (Reply) button. RabbitMQ contract change: deploy Notification and Mailer together, with an empty queue. |
| N6 | `IdentityRoutes.GetUser` and `IUserDirectory.FindAsync`: keep them if the admin send or the e-mails use them (check); otherwise remove them together with the key in `SHARED_SETTINGS`. |
| N7 | Notification unit tests without message cases; live: admin → `direct/batch` and `announcements` still work, bell and e-mail. |

### Frontend

| Ticket | What |
|---|---|
| NF1 | Type `NotificationType` = `'update' \| 'admin'`, without `sender` (avatar with the sender's initials, "Odpowiedz"). The `messages` tab labelled **"Od administratora" / "From admin"** (D-N1). |
| NF2 | "Zobacz wszystkie" (See all) in the bell currently leads to `/app/messages`, which goes away (§ 3). Instead: **loading further pages inside the panel itself** (`nextCursor`), without a separate page (D-N2). |
| NF3 | e2e and mocks (`identity-mock.ts`, bell specs) without the `user` type. |

Design: the mockups `NotifPanel`, `NotifMobile` and BACKEND-FR-TECH § 3 show messages from users: entry in HANDOFF "Design notes".

---

## 3. Panel with only what exists (frontend)

This is ticket **F0** from `DASHBOARD-AND-PHOTO-DROP.md` § 1 (module registry `APP_MODULES`). Additions from the 2026-12-06 decisions:

- Removed modules: **Projects, Messages, Calendar, Files, Settings** (from `APP_MODULES`, `ModuleSlug`, i18n `dashboard.modules.*`, `dashboard.page.*`, `titles.*`, the `:module` routes, `ModulePage`, tests, mega menu).
- The only module: **Photo Drop** ("Zbiórka zdjęć", `photo-drop`, flag `photoDrop`); until PhotoDrop F1 the "Moduły" (Modules) section in the sidebar is empty or hidden.
- The `calendar` component in `libs/shared/ui` stays (UI library, used by `date-picker`); only the module goes away.
- Flags `finance` and `marketplace`: remove from `FeatureFlagsConfiguration` (FeatureFlags.Core), `appsettings*.json`, `deploy/*/config/featureflags`, the frontend model (`feature-flags.models.ts`), specs and e2e mocks. Secret `FEATUREFLAGS_SETTINGS` without them.

---

## 4. Refresh token, "Zapamiętaj mnie" and the sign-in attempt limit (backend Identity + frontend)

### 4.1 Model

- **Access token** (JWT, cookie `token`, as today): short, **15 min** by default (`ExternalAuthorizationConfiguration.Expiry`). The cookie expires together with the JWT.
- **Refresh token**: 32 random bytes (base64url), the database stores **only the SHA-256 hash**. Cookie `refresh_token`: `HttpOnly`, `Secure`, `SameSite` as `token`, `Path=/Identity` (not sent to other services).
- **Without "Zapamiętaj mnie"**: session cookie (no `Expires`, gone when the browser closes), server-side validity **24 h** from the last refresh.
- **With "Zapamiętaj mnie"**: persistent cookie, **30 days** from the last refresh (extended on every rotation), **hard limit of 90 days** from sign-in (then password sign-in).
- **Rotation on every refresh**: the old token is marked as replaced, the new one is in the same family (`FamilyId` = one sign-in on one device).
- **Theft detection**: use of an already replaced token after the grace period → the whole family is invalidated, 401.
- **Grace period of 30 s** (race between tabs/requests): a replaced token used within 30 s of the rotation gets a new access token without a new refresh token (the browser already has the newer one; cookies are shared between tabs).
- On every refresh the account state comes from the database: deleted → 401 and clearing the cookies, blocked → 403 `ACCOUNT_BLOCKED`, role/modules always current (new `AccessStamp`).

### 4.2 Contract

| Endpoint | Change |
|---|---|
| `POST /Identity/SignIn` | new field `rememberMe: bool` (default `false`, backward compatible). Sets `token` and `refresh_token`. |
| `POST /Identity/Refresh` (new) | no body, anonymous, reads `refresh_token`. 200 `IdentityDto` + new cookies; 401 `SESSION_EXPIRED` (missing, expired, invalidated, reused) + clearing both cookies; 403 `ACCOUNT_BLOCKED`. `Cache-Control: no-store`. |
| `GET /Identity/IsAuthorized` | when the access token has expired and `refresh_token` is valid → refreshes silently (like `Refresh`) and returns the user. Application start unchanged on the frontend side. |
| `GET /Identity/Logout` | anonymous (also works with an expired access token): invalidates the family from the cookie, clears both cookies. |
| Password reset, block, account deletion | invalidate **all** of the user's refresh tokens (this also closes the open task "invalidate sessions after a password reset"). |

### 4.3 Backend: tickets

| Ticket | What |
|---|---|
| S1 | Entity `RefreshToken` (Id, UserId, FamilyId, TokenHash unique, RememberMe, CreatedAt, ExpiresAt, FamilyExpiresAt, ReplacedAt, ReplacedById, RevokedAt, RevokedReason), EF configuration, repository (`ExecuteUpdate` when invalidating a family / user), migration `AddRefreshTokens`. |
| S2 | `IRefreshTokenService` (Application) + implementation (Infrastructure): issuing, rotation with a row lock (`SELECT … FOR UPDATE` or a condition in `ExecuteUpdate`), grace period, reuse detection. `TimeProvider` in tests. |
| S3 | `HttpContextTokenService`: second cookie, `Expires` of the `token` cookie = JWT expiry, session vs persistent `refresh_token`. |
| S4 | `SignIn` (+`RememberMe`), `Refresh` (new command/handler), `IsAuthorized` (silent renewal), `Logout` (anonymous, invalidation). Codes `SESSION_EXPIRED` PL/EN in `.resx`. |
| S5 | Invalidation on password reset, block, deletion (soft and permanent). |
| S6 | Cleanup: the existing Identity cleanup job deletes expired/invalidated tokens older than 7 days. |
| S7 | Configuration `RefreshTokenConfiguration` in the Identity `appsettings.json`: `Lifetime` 1 d, `RememberMeLifetime` 30 d, `AbsoluteLifetime` 90 d, `ReuseGracePeriod` 30 s, `CookieName`. Access token `Expiry` 15 min. Secret `IDENTITY_SETTINGS` + `deploy/*/config/identity`. |
| S8 | Unit tests (rotation, grace period, reuse → family, expiry 24 h / 30 d / 90 d, blocked, deleted, sign-out, reset) and live in Docker through the Gateway (cookies, `Path=/Identity`). |
| S9 | `AccessStampRegistry` / `AccessStampSeeder` in Shared compute the lifetime from `Expiry`: check that shortening it to 15 min breaks nothing. |

### 4.4 Frontend: tickets

| Ticket | What |
|---|---|
| SF1 | Checkbox "Zapamiętaj mnie" → `rememberMe` in `SignIn` (`login-form`, `auth-api`, schema). |
| SF2 | `session-renewal.interceptor`: after a 401 it calls **`POST /Identity/Refresh`** (one request for parallel ones, `Refresh` added to `SESSION_REQUESTS`), then repeats the request; a 401 from `Refresh` → signed-out state and `/login`. Renewal after a role change still works (Refresh issues a token with the current `AccessStamp`). |
| SF3 | Proactive renewal (optional): a timer ~1 min before the access token expires, only in the active tab, tab synchronization through `BroadcastChannel`/Web Locks. |
| SF4 | SignalR: after a successful `Refresh` reconnect to the hub (the hub does not close the connection after the JWT expires, open Notification task). |
| SF5 | e2e: `Refresh` mock in `identity-mock.ts`, scenarios: expired token → renewal → repeated request; failed renewal → `/login`; the checkbox sends `rememberMe`. Capacitor: `CapacitorCookies` handles both cookies (check on a device). |

### 4.5 Rollout order

Backend S1–S9 and frontend SF1–SF5 ship together (D-S4), so `Expiry` = 15 min right away. The old frontend with the new backend would get a 401 every 15 min (no SF2): deploy together.

---

### 4.6 Sign-in attempt limit (D-S3)

- Counter per **normalized e-mail**, also for e-mails without an account (otherwise the lockout would reveal that the account exists). Table `SignInAttempts` in Identity (`Key` = e-mail, `FailedCount`, `WindowStartedAt`, `LockedUntil`): works with multiple instances.
- A failed attempt (wrong password or no account) increments the counter; a counter older than 15 min starts over. The fifth failed attempt sets `LockedUntil = now + 5 min`.
- During the lockout every attempt, even with the correct password, gets **429 `TOO_MANY_ATTEMPTS`** with the `Retry-After` header (seconds) and a PL/EN message with the number of minutes; the password is not checked then.
- A successful sign-in resets the counter. An unconfirmed account / an account blocked by an admin is not a "failed attempt" (the password was correct).
- Configuration `SignInThrottlingConfiguration` in Identity: `MaxFailedAttempts` 5, `FailureWindow` 00:15:00, `LockoutDuration` 00:05:00.
- Conscious trade-off: someone who knows the e-mail can block sign-in to that account every 5 min (password reset and session renewal with the refresh token keep working). A per-IP limit separately, if the need arises.
- Frontend: on 429 a message under the sign-in form with `reason` (contains the time), the "Zaloguj" (Sign in) button disabled until `Retry-After` ends.

## 5. Overall order

1. M1–M4 (Mailer) – small, independent.
2. N1–N7 + NF1–NF3 (bell) – together, because the contract changes.
3. F0 from DASHBOARD-AND-PHOTO-DROP (sidebar) + flags `finance`/`marketplace`.
4. S1–S9, then SF1–SF5 (session).
5. Then DASHBOARD-AND-PHOTO-DROP.

## 6. Decisions (agreed 2026-12-06)

| Id | Question | Decision |
|---|---|---|
| D-N1 | Bell tab label after removing messages | "Od administratora" / "From admin" (key `messages` unchanged) |
| D-N2 | "Zobacz wszystkie" in the bell | loading more inside the panel, no separate page |
| D-N3 | Existing `user` messages in the database | deleted by the migration |
| D-S1 | Lifetimes | access 15 min, refresh 24 h (browser session) / 30 days with "Zapamiętaj mnie", hard limit 90 days |
| D-S2 | List of active sessions ("Wyloguj z innych urządzeń", Sign out of other devices) | not now (the `FamilyId` model allows it) |
| D-S3 | Sign-in attempt limit | **5 failed attempts within 15 min → sign-in to that account blocked for 5 min** (§ 4.6) |
| D-S4 | Shortening the access token to 15 min | right away, because backend and frontend ship together |

## 7. Deferred (remind after finishing tasks)

- **"Wyślij pomysł"** (Send an idea, home page) and the **contact form on `/cv`**: today only a message, no backend. User decision of 2026-12-05: do not build them, they may change. Waiting for a new decision: what should happen with the submitted content (e-mail to the owner through Mailer? stored in the database? admin panel?), anti-spam, GDPR consent.
