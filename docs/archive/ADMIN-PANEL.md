# Administrator panel: specification for the backend and the frontend

Status: **proposal of 2026-12-06** (design session with the user). The contract becomes binding only when the backend writes it into `HANDOFF.md` → "Contract changes" (HANDOFF rule: the source of truth is the C# code).
Status board: `HANDOFF.md` → rows "Admin: …". Open decisions: § 7 (until they are made, the default values described with each of them apply).

## 0. Visual design

- Canvas: **https://claude.ai/artifact/5eHb5Gtm7yc9MMjM1gE6iD** ("FR-TECH – Panel administratora", private to the user; ask them for the link if you have no access).
- This is a **separate canvas**, not part of `frontend/.fr-tech-design/` (that folder is overwritten from the designer's canvas). Take texts, colours and layout from it, colours always through theme tokens. Once the designer moves the screens to their canvas, `.fr-tech-design` wins.
- Screens (artboards):

| Artboard | Frontend route | What it shows |
|---|---|---|
| `Main` | `/app/admin` | admin dashboard: 3 quick actions, "Ostatnio wysłane" (Recently sent), "Kto co zobaczy" (Who will see what) |
| `MegaMenu`, `TopNav` | top bar of the panel | "Administracja" (Administration) button with a mega menu ("Komunikacja" / "Użytkownicy i system" / "Szybka akcja": Communication / Users and system / Quick action) |
| `Compose` | `/app/admin/messages/new` | wizard: kind, recipients, title, body, link, "Widoczne do" (Visible until), e-mail, preview in the bell, confirmation, result (also partial failure) |
| `History` | `/app/admin/sent` | sent items: tabs, search, table, "Wycofaj" (Withdraw) |
| `Users` | `/app/admin/users` | list: status tabs with counters, search, role filter, **"Potwierdź konto" (Confirm account) button in the row of an unconfirmed account**, banner "N konta czekają na potwierdzenie" (N accounts are waiting for confirmation) with "Potwierdź wszystkie" (Confirm all), selection and bulk actions, row menu, delete dialog |
| `UserDetail` | `/app/admin/users/:id` | header, banners (unconfirmed / blocked), Role, Module access, Account, Block, Deletion, Activity, Change history (the `status` tweak shows 3 states) |
| `MobileMenu`, `ComposeMobile`, `UsersMobile`, `UserDetailMobile` | as above at 390 px | "Administracja" accordion in the menu sheet; wizard in a single column; list of cards with filters in a 2×2 grid (**no horizontal scrolling**), "Potwierdź konto" on the card, actions in a bottom sheet; details in a single column, a "Zapisz zmiany" (Save changes) bar when there are changes, confirmations in a bottom sheet |

## 1. Roles and permissions

> **Since 2026-12-06 (D1):** only `User` and `Administrator`; the "Moderator" column and the `Staff` policy below are outdated (everything in the panel = Administrator).

Roles (`UserRoleDictionary`: `User`, `Administrator`, one per account, in the JWT `ClaimTypes.Role` claim).

| Action | User | Moderator | Administrator |
|---|---|---|---|
| sees "Administracja" (navbar, sidebar, `/app/admin/**`) | – | ✓ | ✓ |
| user list and details | – | ✓ | ✓ |
| manual e-mail confirmation, new link | – | ✓ | ✓ |
| message to selected people (`direct`) | – | ✓ | ✓ |
| update / announcement for everyone, withdrawal | – | – | ✓ |
| role change, module access, block, deletion | – | – | ✓ |

Policies: the existing `AuthPolicies.Admin` (Administrator) + **new `AuthPolicies.Staff`** (Administrator or Moderator). The Moderator permissions are a proposal (decision D1).

Safeguards (the backend enforces them, the frontend only greys out):
- you cannot change your own role, block or delete yourself (`CANNOT_MODIFY_YOURSELF`, 409),
- you cannot remove the role of, block or delete the **last** active administrator (`LAST_ADMINISTRATOR`, 409).

## 2. Modules and per-user access

Today flags are only global (`FeatureFlagsConfiguration`: dashboard, finance, management, marketplace). New: **revoking access for a specific person**.

- **Today there is only one module: Dashboard** (`dashboard`, flag `FeatureFlags.dashboard`, panel `/app`). The sidebar items Projects, Messages, Calendar, Files and Settings are empty template pages, and the flags `finance`, `management` and `marketplace` have no screens yet, so **we do not show them in the admin panel** (user decision 2026-12-06: the mockup and the panel must not suggest features that do not exist). Further keys are added together with real modules. Preferences (`/app/preferences`) cannot be blocked.
- A revoked `dashboard` works like a disabled flag for that person: after sign-in they stay on the home page, without "Pulpit" (Dashboard) (the same behaviour as with the global flag, HANDOFF "Decisions" 2026-12-06).
- Model: a list of **revoked** modules (`deniedModules`). A new module is available to everyone by default.
- Effective access on the frontend: `global flag enabled` (or a module without a flag) **and** `key ∉ deniedModules`. A module disabled globally shows in the panel as an inactive switch with the description "Wyłączony dla wszystkich (feature flaga)" (Disabled for everyone (feature flag)).
- Backend: every module API (once it exists) checks access the same way; until then the protection is in the frontend menu and guards (the frontend is not a security boundary, so the first module API must add a server-side check, e.g. a `denied_modules` claim in the JWT or a shared filter in `Shared`).

## 3. Backend contract (proposal)

Error format as before: `{ code, reason }` / `VALIDATION_FAILED` with `errors`; `reason` according to `Accept-Language`. JSON camelCase, dates in UTC ISO 8601.

### 3.1 Identity: session

**`IdentityDto`** (SignUp, SignIn, IsAuthorized) gains two fields (backward-compatible change):
```
{ id, email, name, surname, preferences,
  role: "User" | "Administrator",
  deniedModules: string[] }
```
- **Block at sign-in**: `SignIn` of a blocked user → **403 `ACCOUNT_BLOCKED`**, body `{ code, reason, blockedUntil: string|null, blockReason: string|null }` (`blockReason` only when the admin ticked "Pokaż powód" (Show reason); `blockedUntil: null` = indefinitely).
- **`IsAuthorized`**: for a blocked user clears the cookie and returns 403 `ACCOUNT_BLOCKED`; for a deleted one 401. When the role or `deniedModules` changed since the token was issued, it **issues a new JWT** (current role claim), so the change takes effect without signing in again. It is enough to compare the role from the database with the claim, or to add an `AccessStamp` (a Guid changed on every change of role, block or modules, stored in a claim).
- The JWT lives up to 1 h (`ExternalAuthorizationConfiguration.Expiry`), so without an extra mechanism a blocked or demoted user can keep acting for up to an hour on the old token in other services. Decision D2.

### 3.2 Identity: user administration (`/Identity/admin/users`, new controller)

| Method | Path | Policy | Request | Response |
|---|---|---|---|---|
| GET | `/Identity/admin/users` | Staff | query: `query?` (first name, surname, e-mail, contains, case-insensitive), `status?` = `active\|pending\|blocked`, `role?`, `cursor?`, `limit?` (default 20, max 100) | `AdminUserPageDto` |
| GET | `/Identity/admin/users/{id}` | Staff | – | `AdminUserDto` |
| POST | `/Identity/admin/users/{id}/confirm-email` | Staff | – | 204; already confirmed → 204 (idempotent) |
| POST | `/Identity/admin/users/{id}/resend-confirmation` | Staff | – | 204; already confirmed → 409 `EMAIL_ALREADY_CONFIRMED`; token cooldown → 429 `TOO_MANY_ATTEMPTS` + `Retry-After` |
| PUT | `/Identity/admin/users/{id}/role` | Admin | `{ role }` | `AdminUserDto`; 409 `CANNOT_MODIFY_YOURSELF`, `LAST_ADMINISTRATOR` |
| PUT | `/Identity/admin/users/{id}/modules` | Admin | `{ deniedModules: string[] }` (full list; today only `dashboard` is allowed, unknown key → 400 `InvalidValue`) | `AdminUserDto` |
| POST | `/Identity/admin/users/{id}/block` | Admin | `{ until: string\|null, reason: string\|null (≤500), showReason: bool }`; `until` in the future | `AdminUserDto`; 409 as above |
| DELETE | `/Identity/admin/users/{id}/block` | Admin | – | `AdminUserDto` |
| DELETE | `/Identity/admin/users/{id}` | Admin | – | 204; 409 as above |
| POST | `/Identity/admin/users/bulk` | Staff/Admin depending on the action | `{ action: "confirm-email"\|"block"\|"unblock"\|"delete", ids: Guid[] (≤100), block?: {until, reason, showReason} }` | `{ succeeded: Guid[], failed: [{ id, code, reason }] }` (always 200, failures per person) |
| GET | `/Identity/admin/users/{id}/audit` | Staff | `cursor?`, `limit?` | `{ items: AuditEntryDto[], nextCursor }` |
| GET | `/Identity/admin/users/export` | Admin | like the list, without `cursor` | `text/csv` (optional, D5) |

Non-existent `{id}` → 404 `USER_NOT_FOUND`. Missing role → 403 `FORBIDDEN`.

DTOs:
```
AdminUserListItemDto { id, email, name, surname, initials, role,
                       status: "active"|"pending"|"blocked",
                       deniedModules: string[], createdAt, lastSeenAt: string|null }
AdminUserPageDto     { items: AdminUserListItemDto[], nextCursor: string|null,
                       total: number, counts: { all, active, pending, blocked } }
AdminUserDto         = AdminUserListItemDto + { emailConfirmedAt, lastSignInAt,
                       termsAcceptedAt, termsVersion,
                       preferences: { language, emailNotifications },   // read-only
                       block: null | { blockedAt, until, reason, showReason, blockedBy: { id, name } } }
AuditEntryDto        { id, action, details: object|null, actor: { id, name } | null (null = user/system), at }
```
`status`: `blocked` takes precedence over `pending`. `counts` are computed with `query` and `role`, without `status` (the tabs show the numbers for every status).
`action` in the audit: `account-created`, `email-confirmed`, `email-confirmed-by-admin`, `role-changed` (`{from,to}`), `modules-changed` (`{denied}`), `blocked` (`{until,reason}`), `unblocked`, `confirmation-resent`. Deleting an account also deletes its audit; the trace of the deletion stays in the server logs.

### 3.3 Identity: data model (migration)

- `_Identity`: `BlockedAt`, `BlockedUntil` (null with `BlockedAt` set = indefinitely), `BlockReason`, `ShowBlockReason`, `BlockedById`, `LastSignInAt`, `LastSeenAt` (set in `IsAuthorized`, at most once every 5 min), optionally `AccessStamp`.
- A block expires by itself: `BlockedUntil <= now` = active account (no job; the fields may be cleared at the next sign-in).
- New tables: `UserDeniedModules (UserId, Module)` composite PK, cascade; `AdminAuditEntries (Id v7, TargetUserId, ActorId?, Action, DetailsJson, At)` with the index `(TargetUserId, At desc)`.
- Indexes for the list: `lower(Name)`, `lower(Surname)` or trigram (Postgres `pg_trgm`) for `query`; `CreatedAt` for the cursor.

### 3.4 Events (RabbitMQ)

- **`UserDeleted { UserId }`** (Identity → everyone): Notification deletes the recipient's personal notifications and the e-mail throttle; ActionTokens deletes the tokens; Mailer does nothing. Consumers are idempotent.
- **`UserAccessChanged { UserId, Kind: role|modules|blocked|unblocked, AccessStamp }`**: for now for the future mechanism from D2 and for disconnecting SignalR (Notification can close the hub connections of a blocked user).

### 3.5 Notification

| Method | Path | Policy | Notes |
|---|---|---|---|
| POST | `/Notification/direct` | **Staff** (today Admin) | shape unchanged |
| POST | `/Notification/direct/batch` | Staff | `{ recipientIds: Guid[] (1–500, unique), title, text, link?, sendEmail }` → `{ batchId, sent: Guid[], failed: [{ recipientId, code }] }`, 201. Codes: `RECIPIENT_NOT_FOUND`. Validation as for `direct`. |
| GET | `/Notification/admin/sent` | Staff | `type?` = `update\|admin\|direct`, `query?` (title), `cursor?`, `limit?` → `{ items: SentItemDto[], nextCursor }` |
| DELETE | `/Notification/announcements/{id}` | Admin | "Wycofaj" (Withdraw): removes a public announcement/update for everyone, SignalR `NotificationWithdrawn { id }`, 204; non-public → 404 |

```
SentItemDto { id, kind: "update"|"announcement"|"direct", title, createdAt,
              createdBy: { id, name } | null,
              audience: "everyone" | "users",
              recipients: { total, sent, failed, emailed } | null,   // direct only (batch)
              expiresAt: string|null, withdrawn: bool,
              status: "active"|"expired"|"withdrawn"|"sent"|"partial" }
```
Model: `NotificationItem.BatchId?` (Guid) for messages from one send; the history groups by `BatchId` (a single `direct` = a batch with one recipient). `emailed` = number of e-mails actually sent (consent + throttle), so the panel can show "e-mail: 3".
Author names: Notification has `IUserDirectory` (Identity internal); for the list use a batch query or store `CreatedByName` at creation.

## 4. Frontend: implementation plan

The conventions from `.claude/notes/DESIGN-SYNC.md` apply (Transloco, Signal Forms + Zod Mini, ZardUI, tokens, `apiErrorInterceptor`, a guard on every route, no `as const`).

- **Libraries**: `libs/admin/data-access` (`type:data-access`, `scope:admin`): `AdminUsersApi`, `AdminNotificationsApi`, Zod schemas **only from the entry in "Contract changes"** (mocks before that). `libs/admin/feature-admin` (`type:feature`, `scope:admin`): pages, i18n `src/i18n/{pl,en}.json` with the texts from the canvas.
- **Routes** (children of `/app` in the dashboard shell), constants in `APP_PATHS`: `admin` `/app/admin`, `adminCompose` `/app/admin/messages/new` (query `?type=update|announcement|direct`, so that quick actions and the mega menu open the right kind), `adminSent` `/app/admin/sent`, `adminUsers` `/app/admin/users` (filters in the query: `status`, `role`, `q`), `adminUser` `/app/admin/users/:id`.
- **Guards**: a new `roleGuard(...roles)` on the `admin` parent (Staff); Admin-only children (`Compose` for update/announcement, actions in `UserDetail`) hide or grey out controls according to the role. `moduleGuard(key)` = `featureGuard` + `!deniedModules.includes(key)`; add to the `app.routes.spec.ts` test.
- **AuthStore**: `role`, `deniedModules`, computed `isStaff`, `isAdmin`, `hasModule(key)`. The sidebar hides modules without access and shows the "Administracja" section ("Panel administratora", "Użytkownicy" with the `counts.pending` counter, "Nowa wiadomość", "Wysłane": Admin panel, Users, New message, Sent) only for Staff.
- **Panel navbar**: "Pulpit", **"Administracja ▾"** (Staff only), "O nas" (About), "Kontakt" (Contact). Mega menu: look up the ZardUI equivalent (Navigation Menu / Popover / Dropdown) and do not guess. Requirements: `aria-expanded`, `aria-controls`, Esc and clicking outside close it, focus returns to the button, arrows/Tab move between items. "Wkrótce" (Coming soon) items (Feature flags) as inactive with `aria-disabled`. Mobile: "Administracja" accordion in the sidebar sheet (`MobileMenu`).
- **Wizard** (`Compose`): title ≤120, body ≤1000 with counters, link as in the backend validator (`/…` without `//` and `/\`, or `https://`), `expiresAt` in the future, recipients through `GET /Identity/admin/users?query=` with a 250 ms debounce, max 500. Sending: `direct/batch`; until it exists, a loop over `direct` (max 4 in parallel) collecting the failures. Confirmation dialog, then a result screen with the list of failures and "Spróbuj ponownie" (Try again) only for them. The preview uses the bell item component (icon and label as `label` from the backend: `update` → "Aktualizacja" (Update), `admin` → "Administrator").
- **Manual account confirmation** (user requirement): in the row of an unconfirmed account a visible "Potwierdź konto" button (not only in the menu), in the banner "Potwierdź wszystkie" (`bulk` with `confirm-email` for all `pending` in the current filter), the same on mobile cards and in the details. After success the row immediately changes its status to "Aktywny" (Active), the sidebar counter decreases.
- **Users**: table in `overflow-x: auto`, selection and a bulk action bar (`bulk`), result with failures in a snackbar. The delete dialog offers "Zablokuj zamiast tego" (Block instead). On mobile cards (`UsersMobile`); status tabs in a 2×2 grid, never scrolled horizontally.
- **Details**: sections as on the canvas (mobile: `UserDetailMobile`, saving role and access with a single "Zapisz zmiany" bar); changing the role to Administrator and blocking through an AlertDialog; deletion only after typing the e-mail address; preferences read-only. Own account: role, block and delete controls disabled with a hint.
- **Sign-in**: handle 403 `ACCOUNT_BLOCKED`: a message in the form ("Konto zablokowane do {data}" (Account blocked until {date}) / "bezterminowo" (indefinitely) + reason, if one came). This state is not on the canvas: report it under "Design notes", and until there is a mockup use the form error style.
- **Live**: after `NotificationWithdrawn` the bell removes the item (when the hub is wired up).

## 5. Work order (tickets)

Backend (B), frontend (F). The frontend can start the screens on mocks right away, but integrates only after status B: done.

| # | Task | Depends on |
|---|---|---|
| B1 | `role` + `deniedModules` in `IdentityDto`, JWT refresh in `IsAuthorized`, `Staff` policy | – |
| B2 | user list and details (+ `LastSignInAt`, `LastSeenAt`) | B1 |
| B3 | manual e-mail confirmation, new link | B2 |
| B4 | role change with safeguards | B2 |
| B5 | module access (`UserDeniedModules`) | B2 |
| B6 | block/unblock, 403 at `SignIn`/`IsAuthorized` | B2 |
| B7 | account deletion + `UserDeleted` and consumers | B2 |
| B8 | change log (audit) + bulk actions | B3–B7 |
| B9 | Notification: `Staff` on `direct`, `direct/batch`, `admin/sent`, withdrawal | – |
| B10 | CSV export (optional) | B2 |
| F1 | AuthStore (role, modules), `roleGuard`, `moduleGuard`, sidebar section | B1 (mock earlier) |
| F2 | "Administracja" in the navbar (mega menu) + mobile accordion | F1 |
| F3 | `/app/admin` (dashboard) | F1 |
| F4 | wizard + preview + result | F1, B9 |
| F5 | sent items | B9 |
| F6 | user list | B2 |
| F7 | user details | B3–B8 |
| F8 | `ACCOUNT_BLOCKED` at sign-in | B6 |

After each stage: the backend adds an entry to "Contract changes" and the B status; the frontend ticks off F (HANDOFF rules).

## 6. Tests that must be written

- Backend: the `CANNOT_MODIFY_YOURSELF` and `LAST_ADMINISTRATOR` safeguards (role, block, deletion, bulk), a block expiring over time (`TimeProvider`), `SignIn` of a blocked user, `status` with `blocked` precedence, `counts`, cursor, policies (User → 403, Moderator → 403 on Admin actions), a batch with some non-existent recipients, idempotent `UserDeleted` consumer.
- Frontend: guards (`roleGuard`, `moduleGuard`) and `app.routes.spec.ts`, the sidebar hides modules from `deniedModules`, character counter and link validation, partial send result, the delete dialog requires the e-mail, the mega menu from the keyboard (Esc, focus), views at 390/768/1440 px in both themes.

## 7. Decisions (settled 2026-12-06)

- **D1** Only the roles `User` and `Administrator`; Moderator removed from the system (the `AdminPanel` migration moves any moderators to `User`). Everything in the panel only for the Administrator; the "Moderator" part of the § 1 table is outdated.
- **D2** Immediately in all services: an `access_stamp` claim in the JWT, a registry in `Shared` (`AddAccessRevocation`) fed by the `UserAccessChanged` event; old token → 401, `IsAuthorized` issues a new one.
- **D3** Soft deletion, 30-day retention, then a job deletes the account and publishes `UserDeleted` (Notification cleans up the data). Status `deleted`, action `restore`.
- **D4** E-mails about block, unblock and role change (Mailer `AccountNoticeEmail`, template `base`, PL/EN).
- **D5** CSV export in the first version (`GET admin/users/export`).
- **D6** The panel requires the `Administrator` role **and** the `management` flag.

Binding contract: HANDOFF "Contract changes", entry 2026-12-06 "panel administratora" (it takes precedence over § 3 of this file).
