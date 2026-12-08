# Account settings and text scaling

Specification of 2026-12-08: decisions, contract, screens. Mockups: `docs/design/account-settings/index.html` (open it in a browser; switches at the top: screen, theme, width). The folder `frontend/.fr-tech-design/` is overwritten by the canvas, so the mockups live here; the designer moves them to the canvas (HANDOFF "Design notes").

## 1. Goal and scope

Users manage their account themselves: personal data, password, 2FA, Google connection, sessions, deactivation and deletion. Preferences (appearance) stay separate and gain text scaling.

- **Gear menu** (mockup `GearPanel`): header with avatar, **"Preferencje"** (Preferences; "Motyw, język, rozmiar tekstu") → `/app/preferences`, **"Ustawienia konta"** (Account settings; "Dane, hasło, bezpieczeństwo, sesje") → `/app/settings`, **"Wyloguj"** (Sign out).
- **Preferences** (`/app/preferences`): "Wygląd" (Appearance), **"Rozmiar tekstu" (Text size, new)**, "Język" (Language), "Powiadomienia" (Notifications). The "Konto Google" (Google account) card disappears from here and moves to Settings.
- **Account settings** (`/app/settings`), three tabs (child routes, `routerLink`, on mobile a scrollable tab bar):
  - **"Profil"** (Profile) `/app/settings/profile`: personal data, e-mail address;
  - **"Bezpieczeństwo"** (Security) `/app/settings/security`: password, two-step verification, Google account, active sessions;
  - **"Konto"** (Account) `/app/settings/account`: deactivation, deletion (danger zone).
- Out of scope: changing the profile picture, passkeys, 2FA via SMS/e-mail, data export, activity logs, IP geolocation.

## 2. Decisions (D-U1 … D-U10)

- **D-U1 Account without a password (created through Google).** Research: Atlassian and similar services make an account with social login set a password **through a link sent by e-mail** (support.atlassian.com, "Log in with a third-party account": "Can't log in?" → link by e-mail). OWASP/ASVS 2.1.5: changing a password requires the current password; without it a hijacked session could take over the account. Hence:
  - The account has `HasPassword` (`IdentityDto.hasPassword`). An account created through Google has `false`; setting a password via reset or link changes it to `true`. Migration: accounts with `GoogleSubject` → `false`, all others → `true`. Today an account created through Google cannot be told apart from an account with a password that was later linked to Google. The mistake is safe, though: such a user sees "Wyślij link do ustawienia hasła" and their existing password still works for sign-in (`HasPassword` only drives the UI and the actions that require a password). Signing in with the correct password sets `HasPassword = true`.
  - `hasPassword = true`: the "Hasło" (Password) card → "Zmień hasło" (Change password: current, new, repeat).
  - `hasPassword = false`: the "Hasło" card says "Logujesz się przez Google. Ustaw hasło, aby logować się też e-mailem." (You sign in with Google. Set a password to also sign in with e-mail.) → **"Wyślij link do ustawienia hasła"** (Send a link to set a password) → e-mail with a link to the existing `/reset-password?token=…` (the same token and page as "Nie pamiętasz hasła?", 60 min, single use, different e-mail subject and body).
  - Actions that require a password (e-mail change, 2FA, unlinking Google) are disabled for an account without a password, with the hint "Najpierw ustaw hasło" (Set a password first). Deactivation and deletion of an account without a password: confirmation through a link in an e-mail (D-U8).
- **D-U2 Personal data.** Editable: first name, surname (the same rules as sign-up: required, ≤ 50 characters, no control characters; the `PersonName` rule is shared with sign-up). No password required. Saved with the "Zapisz zmiany" (Save changes) button (a form, not autosave), snackbar "Zapisano zmiany" (Changes saved).
- **D-U3 E-mail change.** New address + current password → confirmation link to the **new** address (24 h); to the old address the e-mail "Prośba o zmianę adresu" (Address change request) explaining what to do if it was not you. Until confirmation the account keeps the old address; the card shows "Czeka na potwierdzenie: nowy@…" (Waiting for confirmation) with "Wyślij ponownie" (Resend) and "Anuluj" (Cancel). After confirmation (`/confirm-email-change?token=…`, no sign-in required): address changed, all sessions signed out, e-mail "Adres e-mail zmieniony" (E-mail address changed) to the old address. Address already taken: `EMAIL_TAKEN` at confirmation and at the request (enumeration as in sign-up, HANDOFF "Open"). The Google connection stays (Google links by `sub`, not by e-mail).
- **D-U4 Password change.** Current + new (8–128, a digit, as in sign-up) + repeat (frontend). After the change: other sessions signed out (the current one stays), e-mail "Hasło zostało zmienione" (Your password was changed). Wrong current password: `INVALID_PASSWORD`, counted towards the sign-in attempt limit (5 in 15 min → 5 min lockout, `TOO_MANY_ATTEMPTS`). New = current: `PASSWORD_UNCHANGED`. A password reset from the e-mail also signs out all sessions (today it does not, BACKEND-FR-TECH § 2.4 "opcjonalnie później").
- **D-U5 Two-step verification (TOTP, RFC 6238).** App: Google Authenticator or any compatible one (Microsoft Authenticator, 1Password…), 6 digits, 30 s, SHA-1, tolerance ±1 step, a code does not work twice.
  - Enabling (wizard in a dialog): 1) current password, 2) QR code (`otpauth://totp/FR-TECH:{email}?secret=…&issuer=FR-TECH`, the frontend draws the QR with the `qrcode` library) + key for manual entry, 3) code from the app, 4) **10 recovery codes** (shown once, "Pobierz .txt" (Download .txt), "Kopiuj" (Copy), confirmation "Zapisałem kody" (I have saved the codes)). Secret encrypted (Data Protection), recovery codes stored as hashes, single use.
  - Password sign-in with 2FA: `SignIn` sets no cookies and responds with `{ code: "TWO_FACTOR_REQUIRED", challenge }`; a second screen "Weryfikacja dwuetapowa" (Two-step verification) with a 6-digit field and the link "Użyj kodu zapasowego" (Use a recovery code). The challenge is valid for 5 min, 5 attempts; wrong codes count towards the sign-in limit. "Zapamiętaj mnie" (Remember me) from the first step is carried over.
  - **Sign-in through Google skips 2FA** (Google protects it); likewise the "Ustaw hasło" (Set password) link and the password reset do not ask for a code.
  - Disabling: password + code (or a recovery code). "Wygeneruj nowe kody zapasowe" (Generate new recovery codes): password; the old codes stop working. E-mail on enabling and on disabling.
  - The administrator does not see the secret; the admin panel has only a "2FA" badge and the action "Wyłącz 2FA" (Disable 2FA) (when the user lost the phone and the codes, after verifying identity outside the application). The admin action goes to the audit log.
- **D-U6 Google account.** Card "Konto Google": not linked → "Połącz z Google" (Connect with Google) (existing flow `/Identity/Google/Start?link=true`); linked → the Google account address (new field `googleEmail`) and **"Odłącz"** (Unlink) (current password; unavailable without a password: "Ustaw hasło, zanim odłączysz Google – inaczej stracisz dostęp" (Set a password before you unlink Google, otherwise you will lose access)). The linking result returns to `/app/settings/security?google=linked|failed` (today `/app/preferences`).
- **D-U7 Active sessions.** Session = one sign-in on one device (a refresh token family). List: browser and OS (from `User-Agent`, parsed on the backend), device type (desktop/phone/tablet), sign-in method (password/Google), partly masked IP address (`83.24.•.•`), sign-in date, last activity (token refresh, to the minute), a **"To urządzenie"** (This device) badge at the top of the list. Actions: "Wyloguj" (Sign out) next to a session (no password, except the current one), "Wyloguj wszystkie inne" (Sign out all others). **Revoking a session** invalidates the refresh token family, changes `AccessStamp` and publishes the existing `UserAccessChanged` message (RabbitMQ). Current tokens carry the `session_id` claim. The other devices can renew a valid session through refresh. Expired and revoked sessions are not shown; session rows are deleted 30 days after the session ends.
- **D-U8 Deactivation and deletion.**
  - **Deactivation** (temporary): account disabled with no end date: all sessions signed out, no notification e-mails, Photo Drop events closed to guests (the guest link shows "niedostępne" (unavailable)), status "Dezaktywowane" (Deactivated) in the admin panel. **Signing in restores the account**: after a successful sign-in (password + 2FA, or Google) the screen "Twoje konto jest dezaktywowane" (Your account is deactivated) → "Aktywuj konto" (Activate account) / "Anuluj" (only the button activates the account and signs in).
  - **Deletion** (permanent, with a period to change one's mind): **30 days** (the same retention as deletion by an admin, D3), during which it behaves like deactivation; after 30 days the existing `DeletedAccountsPurgeService` job deletes the account and publishes the deletion to the other services (Photo Drop, notifications, tokens). Signing in during that time → screen "Konto zostanie usunięte {data}" (The account will be deleted on {date}) → "Przywróć konto" (Restore account) / "Anuluj". E-mail when scheduled (with the date and how to restore) and after permanent deletion.
  - Confirmation: password (account with a password) or a link from an e-mail (account without a password, D-U1), plus for deletion typing the word **USUŃ** (EN: **DELETE**). The last active administrator cannot deactivate or delete themselves (`LAST_ADMINISTRATOR`, the same rule as in the admin panel).
  - Deletion by an admin (D3) is irreversible for the user: signing in does not restore the account. The admin panel distinguishes "Usunięte przez użytkownika" (Deleted by the user) from "Usunięte przez administratora" (Deleted by an administrator).
- **D-U9 Text size.** `preferences.textScale`: `"sm" | "md" | "lg" | "xl"` = 90 / 100 / 112.5 / 125 % (`font-size` on `<html>`, the whole layout in `rem`). Default `md`. Card in Preferences: a `radiogroup` with 4 "Aa" tiles in four sizes ("Mały", "Standardowy", "Duży", "Bardzo duży": Small, Standard, Large, Extra large) and a sample sentence preview below; saved like the other preferences (optimistic, "Zapisano zmiany"). Guest: `localStorage` only (no UI, the value stays after sign-out). Only in Preferences, not in the sidebar.
- **D-U10 E-mails** (Mailer, PL/EN according to preferences, style of the existing templates; the designer moves them to `.fr-tech-design/emails`): `password-set-link`, `password-changed`, `email-change-confirm` (to the new address), `email-change-requested` (to the old one), `email-changed` (to the old one), `two-factor-enabled`, `two-factor-disabled`, `account-deactivated`, `account-deletion-scheduled`, `account-deleted`, `account-action-confirm` (link for an account without a password). Every security e-mail contains the sentence "Jeśli to nie Ty, zresetuj hasło" (If this was not you, reset your password) with a link to `/forgot-password`.

## 3. Contract (Identity, everything behind the Gateway `/Identity/...`, signed in unless noted)

Error format as in API-CONTRACTS.md (`{ code, reason }`, validation `VALIDATION_FAILED`). Names follow the convention `POST /Identity/ActionName`.

| Method and path | Body | Response | Errors |
|---|---|---|---|
| `GET /Identity/Account` | — | `AccountDto { id, email, name, surname, hasPassword, pendingEmail?, twoFactorEnabled, recoveryCodesLeft, google: { linked, email? }, createdAt }` | 401 |
| `POST /Identity/UpdateProfile` | `{ name, surname }` | 200 `IdentityDto` | 400 |
| `POST /Identity/RequestEmailChange` | `{ newEmail, password }` | 204 | 400 `EMAIL_TAKEN`, `EMAIL_UNCHANGED`, `INVALID_PASSWORD`, `PASSWORD_REQUIRED`; 429 |
| `POST /Identity/ResendEmailChange` / `CancelEmailChange` | — | 204 | 400 `NO_PENDING_EMAIL_CHANGE`; 429 |
| `POST /Identity/ConfirmEmailChange` (no sign-in) | `{ token }` | 200 `{ email }` | 400 `InvalidAccountLink`, `EMAIL_TAKEN` |
| `POST /Identity/ChangePassword` | `{ currentPassword, newPassword }` | 204 | 400 `INVALID_PASSWORD`, `PASSWORD_UNCHANGED`, `PASSWORD_NEEDS_DIGIT`, `PASSWORD_REQUIRED`; 429 |
| `POST /Identity/SendSetPasswordLink` | — | 204 | 400 `PASSWORD_ALREADY_SET`; 429 (1/min) |
| `POST /Identity/TwoFactor/Setup` | `{ password }` | 200 `{ secret, otpauthUri }` | 400 `INVALID_PASSWORD`, `TWO_FACTOR_ALREADY_ENABLED`, `PASSWORD_REQUIRED` |
| `POST /Identity/TwoFactor/Enable` | `{ code }` | 200 `{ recoveryCodes: string[10] }` | 400 `INVALID_TWO_FACTOR_CODE`, `TWO_FACTOR_SETUP_EXPIRED` |
| `POST /Identity/TwoFactor/Disable` | `{ password, code }` (`code` = TOTP or recovery code) | 204 | 400 `INVALID_PASSWORD`, `INVALID_TWO_FACTOR_CODE` |
| `POST /Identity/TwoFactor/RecoveryCodes` | `{ password }` | 200 `{ recoveryCodes }` | 400 `INVALID_PASSWORD`, `TWO_FACTOR_NOT_ENABLED` |
| `POST /Identity/SignIn` (changed) | unchanged | 200 `IdentityDto` **or** 200 `{ code: "TWO_FACTOR_REQUIRED", challenge }` (no cookies) | as today + `ACCOUNT_DEACTIVATED`/`ACCOUNT_PENDING_DELETION` (see below) |
| `POST /Identity/SignIn/TwoFactor` (no sign-in) | `{ challenge, code?, recoveryCode? }` | 200 `IdentityDto` (cookies) | 400 `INVALID_TWO_FACTOR_CODE`, `TWO_FACTOR_CHALLENGE_EXPIRED`; 429 |
| `POST /Identity/Google/Unlink` | `{ password }` | 204 | 400 `INVALID_PASSWORD`, `PASSWORD_REQUIRED`, `GOOGLE_NOT_LINKED` |
| `GET /Identity/Sessions` | — | `SessionDto[] { id, current, browser, os, device: "desktop"\|"mobile"\|"tablet", method: "password"\|"google", ipMasked, createdAt, lastSeenAt }` | 401 |
| `DELETE /Identity/Sessions/{id}` | — | 204 | 404 `SESSION_NOT_FOUND`, 400 `CANNOT_REVOKE_CURRENT` |
| `POST /Identity/Sessions/RevokeOthers` | — | 200 `{ revoked }` | — |
| `POST /Identity/DeactivateAccount` | `{ password? }` | 204 (account with a password: signed out) / 202 (without a password: link sent) | 400 `INVALID_PASSWORD`, `LAST_ADMINISTRATOR` |
| `POST /Identity/DeleteAccount` | `{ password?, confirmation: "USUŃ"\|"DELETE" }` | 204 `{ deletionAt }` / 202 (link) | 400 `INVALID_PASSWORD`, `CONFIRMATION_MISMATCH`, `LAST_ADMINISTRATOR` |
| `POST /Identity/ConfirmAccountAction` (no sign-in) | `{ token }` | 200 `{ action: "deactivate"\|"delete", deletionAt? }` | 400 `InvalidAccountLink` |
| `POST /Identity/ReactivateAccount` (no sign-in) | `{ reactivation }` | 200 `IdentityDto` (cookies) | 400 `REACTIVATION_EXPIRED` |
| `POST /Identity/UpdatePreferences` (changed) | + `textScale?` | 200 full `preferences` with `textScale` | 400 |

- `SignIn` (password, after 2FA) and the return from Google for an account that is deactivated or in the deletion period: 200 `{ code: "ACCOUNT_DEACTIVATED" | "ACCOUNT_PENDING_DELETION", reactivation, deletionAt? }` without cookies; Google returns to `/login?reactivate={reactivation}`. `reactivation` is valid for 5 min.
- `IdentityDto` gains `hasPassword` and `twoFactorEnabled`; `preferences` gains `textScale`.
- Gateway limits (per IP/min): `SignIn/TwoFactor` 20, `ChangePassword`, `RequestEmailChange`, `TwoFactor/*`, `Google/Unlink`, `DeactivateAccount`, `DeleteAccount` 10, `SendSetPasswordLink`, `ResendEmailChange` 5, `ConfirmEmailChange`, `ConfirmAccountAction`, `ReactivateAccount` 10.
- New settings (secret `IDENTITY_SETTINGS`): `AccountLinksConfiguration.ConfirmEmailChangeUrl`, `ConfirmAccountActionUrl`; `TwoFactorConfiguration { Issuer: "FR-TECH", ChallengeLifetime: "00:05:00" }`; `SessionConfiguration { RetentionAfterEnd: "30.00:00:00" }`. `ActionTokens` gains the purposes `EmailChange` (24 h), `SetPassword` (60 min, the same as reset), `AccountAction` (60 min).

## 3a. Validation (frontend and backend, the same rules)

Backend: FluentValidation, error codes as in `backend-api`, PL/EN messages in `.resx`. Frontend: form validators (Angular Signal Forms / Reactive, as in sign-up), message under the field after leaving the field or attempting to submit, the button always enabled (a submit attempt shows the errors), a backend error mapped to the field by `code` (keys `settings.errors.*`). The frontend is never the only check.

| Field | Rule (both sides) | Backend error code | Frontend only |
|---|---|---|---|
| first name, surname | required after `trim`, ≤ 50 (as in sign-up), no control characters | `NotEmpty`, `MaximumLength`, `INVALID_CHARACTERS` | "Zapisz" (Save) button disabled when nothing changed |
| new e-mail | required, e-mail format, ≤ 254, different from the current one (case-insensitive) | `INVALID_EMAIL`, `MaximumLength`, `EMAIL_UNCHANGED`, `EMAIL_TAKEN` | — |
| current password (every dialog) | required, ≤ 1024 | `NotEmpty`, `INVALID_PASSWORD` | — |
| new password | 8–128, at least one digit, different from the current one | `MinimumLength`, `MaximumLength`, `PASSWORD_NEEDS_DIGIT`, `PASSWORD_UNCHANGED` | indicator of met requirements |
| repeat password | — | — | equal to the new one (`passwordsMismatch`) |
| 2FA code | exactly 6 digits (spaces removed) | `INVALID_TWO_FACTOR_CODE` | field `inputmode="numeric"`, `autocomplete="one-time-code"`, submitted after the 6th digit |
| recovery code | format `xxxx-xxxx` (a–z, 0–9, hyphen optional, case-insensitive) | `INVALID_TWO_FACTOR_CODE` | — |
| deletion confirmation | exactly `USUŃ` (PL) / `DELETE` (EN), case-insensitive | `CONFIRMATION_MISMATCH` | "Usuń konto" (Delete account) button enabled only after the correct word |
| `textScale` | one of `sm`, `md`, `lg`, `xl` | `INVALID_TEXT_SCALE` | — |
| session id | GUID belonging to the user, not the current one | `SESSION_NOT_FOUND`, `CANNOT_REVOKE_CURRENT` | no button next to the current one |
| `challenge`, `reactivation`, tokens from links | required, ≤ 512 | `TWO_FACTOR_CHALLENGE_EXPIRED`, `REACTIVATION_EXPIRED`, `InvalidAccountLink` | — |

- Account state rules (backend, 400 codes): `PASSWORD_REQUIRED` (the action requires a password, the account has none), `PASSWORD_ALREADY_SET`, `TWO_FACTOR_ALREADY_ENABLED`, `TWO_FACTOR_NOT_ENABLED`, `TWO_FACTOR_SETUP_EXPIRED` (wizard older than 10 min), `GOOGLE_NOT_LINKED`, `NO_PENDING_EMAIL_CHANGE`, `LAST_ADMINISTRATOR`.
- Limits: a wrong password or code in any dialog counts towards the sign-in lockout (5 in 15 min → `TOO_MANY_ATTEMPTS` + `retryAfterSeconds`); the frontend shows a countdown as on sign-in (`cooldown.ts`).
- Tests: every rule has a validator test (backend) and a form component test (frontend).

## 4. Data (Identity)

- `Identities`: `HasPassword bool`, `PasswordChangedAt?`, `PendingEmail?`, `TwoFactorSecret?` (encrypted), `TwoFactorEnabledAt?`, `DeactivatedAt?`, `GoogleEmail?`. Self-deletion = `DeletedAt` + `DeletedById = Id`.
- New table `TwoFactorRecoveryCodes (Id, UserId, CodeHash, UsedAt?)`.
- New table `UserSessions (Id = FamilyId, UserId, Method, Browser, Os, Device, IpAddress, UserAgent ≤ 512, CreatedAt, LastSeenAt, EndsAt, RevokedAt?)`; `RefreshTokens.FamilyId` → FK.
- Existing refresh token families without a session: the migration creates rows with "Nieznana przeglądarka" (Unknown browser).

## 5. Screens (mockups in `docs/design/account-settings/`)

| Mockup | Route / place |
|---|---|
| Gear menu with "Ustawienia konta" | dropdown in the panel (desktop and mobile) |
| Preferences + Text size | `/app/preferences` |
| Settings → Profile | `/app/settings/profile` (+ the "waiting for confirmation" state) |
| Settings → Security | `/app/settings/security` (account with a password and Google account without a password) |
| Dialogs: password change, e-mail change, 2FA wizard (4 steps), disabling 2FA, unlinking Google, signing out all sessions | dialogs (ZardUI dialog), full screen from the bottom on mobile |
| Settings → Account | `/app/settings/account`, deactivation and deletion dialogs |
| Sign-in: second 2FA step, recovery code | `/login` (the same layout as sign-in) |
| Sign-in: account deactivated / in the deletion period | `/login` |
| E-mail change confirmation, confirmation of an action from a link | `/confirm-email-change`, `/confirm-account-action` (layout like `ConfirmEmail*`) |

The PL texts in the mockups are final; the frontend translates them to EN in `i18n`. The sidebar in `/app/settings/*` has no active item (like Preferences). Header "Konto / Ustawienia" (Account / Settings).

## 6. Rollout order

Backend before frontend (CLAUDE.md), in packages, each closed with a HANDOFF entry:
1. `textScale` preference + frontend (smallest, independent).
2. Gear menu, `/app/settings` skeleton, Profile (first name, surname), moving the Google card.
3. Password: `HasPassword`, change, "Ustaw hasło" link, sign-out after reset.
4. Sessions: `UserSessions`, `sid`, `SessionRevoked`, list and sign-out.
5. 2FA: wizard, second sign-in step, recovery codes, admin action.
6. E-mail change.
7. Google: unlinking, `googleEmail`.
8. Deactivation and deletion, screens at sign-in, statuses in the admin panel.
9. E-mails, Gateway limits, documentation (KONTRAKT, ARCHITECTURE, terms of service: a § on account deletion instead of "na prośbę e-mailem" (on request by e-mail)).
