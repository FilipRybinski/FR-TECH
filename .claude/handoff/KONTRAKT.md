# Kontrakt API (stan obecny)

Aktualny kształt API, z którego frontend pisze schematy Zod. Źródło prawdy to kod (ścieżki rekordów C# niżej) i Swagger serwisu w `Development`; ten plik je streszcza. **Nowe zmiany** backend wpisuje najpierw w `HANDOFF.md` „Zmiany kontraktu”; po wdrożeniu we frontendzie (F: done) przenosi je tutaj, do sekcji serwisu.

Wspólne:
- Błąd domenowy `{ code, reason }`; walidacja 400 `{ code: "VALIDATION_FAILED", reason, errors: { poleCamelCase: [{ code, message, params }] } }`. `reason`/`message` w języku `Accept-Language` (`pl`|`en`, domyślnie `pl`). Kody wbudowane: `NotEmpty`, `MinimumLength`, `MaximumLength`, `EmailAddress`, `InvalidValue` (też zły JSON; pole `body` przy braku treści).
- Czasy w UTC z `Z`, daty `YYYY-MM-DD`, JSON camelCase. Kursory nieprzezroczyste (`cursor` → `nextCursor`, `null` = koniec).
- 429 `TOO_MANY_ATTEMPTS` z nagłówkiem `Retry-After` (s): limity serwisów i Gateway (ogólny per IP oraz `SignIn` 20/min, `SignUp`/`ForgotPassword`/`ResendConfirmationEmail` 5/min, `ResetPassword`/`ConfirmEmail`/`Unsubscribe` 10/min na IP).
- Odpowiedzi prywatne `Cache-Control: no-store`; publiczne cache'uje tylko Gateway.
- 401 z sesją: frontend raz woła `GET /Identity/IsAuthorized` (nowy token z aktualną rolą/modułami albo 403 `ACCOUNT_BLOCKED` / `null`), potem powtarza żądanie; `null` = wylogowanie.

## Identity

**Konto i sesja** (`Identity.Api/Controllers/IdentityController.cs`; `IdentityDto` → `Identity.Core/DTO/IdentityDto.cs`)
- `IdentityDto { id, email, name, surname, role: "User"|"Administrator", deniedModules: string[], googleLinked: bool, preferences: { theme, language, emailNotifications } }`.
- `POST /Identity/SignUp { email (≤ 254), name (1–50), surname (1–50), password (8–128, cyfra), acceptTerms, language? }` → `IdentityDto`. Kody: `EMAIL_TAKEN`, `PASSWORD_NEEDS_DIGIT`, `TERMS_NOT_ACCEPTED`, `INVALID_LANGUAGE`. Mail z potwierdzeniem w tle.
- `POST /Identity/SignIn { email (≤ 254), password, rememberMe? }` → `IdentityDto`, ciasteczka `token` (JWT 15 min) i `refresh_token` (`Path=/Identity`; z `rememberMe` 30 dni, bez: sesyjne i 24 h; limit 90 dni). 400 `InvalidCredentials`, 400 `EmailNotConfirmed`, 403 `ACCOUNT_BLOCKED { blockedUntil, blockReason }`, 429 `TOO_MANY_ATTEMPTS { retryAfterSeconds }` (5 prób / 15 min na adres → 5 min).
- `POST /Identity/Refresh` (bez body) → `IdentityDto` + nowe ciasteczka. 401 `SESSION_EXPIRED` (ciasteczka usunięte), 403 `ACCOUNT_BLOCKED`. Ten sam token w ciągu 30 s (równoległe karty) → 200 z samym nowym `token`.
- `GET /Identity/IsAuthorized` → `IdentityDto | null`; bez ważnego `token` sam odnawia sesję z `refresh_token`.
- `POST /Identity/Logout` → `bool`; unieważnia refresh token urządzenia, kasuje oba ciasteczka (działa z wygasłą sesją).
- `POST /Identity/ConfirmEmail { token }` → 204; 400 `InvalidAccountLink`. `POST /Identity/ResendConfirmationEmail { email }` → 204 zawsze. `POST /Identity/ForgotPassword { email }` → 204 zawsze. `POST /Identity/ResetPassword { token, password (8–128, cyfra) }` → 204; 400 `InvalidAccountLink`. Dwa kliknięcia jednym linkiem: 204 i 400.
- `POST /Identity/UpdatePreferences { theme?, language?, emailNotifications? }` (zalogowany) → `PreferencesDto`; `INVALID_THEME`, `INVALID_LANGUAGE`.
- `POST /Identity/Unsubscribe { token }` → `{ maskedEmail }`; 400 `InvalidAccountLink`.

**Google** (`GoogleSignInController.cs`): `GET /Identity/Google/Available` → `bool`; `GET /Identity/Google/Start?acceptTerms=&link=` (przekierowanie do Google); callback wraca na `/app` (nowe/istniejące konto), `/app/preferences?google=linked|failed` (łączenie) albo `/login?google=failed`. Łączenie wymaga sesji; konto Google może mieć inny adres niż konto FR-TECH, ale 1 konto Google = 1 konto FR-TECH.

**Pulpit** (`DashboardController.cs`, `Identity.Core/DTO/DashboardLayoutDto.cs`)
- `GET /Identity/Dashboard` → `{ version, desktop: TileDto[], mobile: TileDto[] | null, updatedAt | null }` (nic nie zapisano: `version 0`, `desktop []`). `TileDto { module, x, y, w, h }` (od 1).
- `PUT /Identity/Dashboard { version, desktop, mobile }` → `DashboardLayoutDto` z `version + 1`; inna wersja → 409 `DASHBOARD_CONFLICT`. Siatka: desktop 4 kolumny, mobile 2, `h` 1–3, `y` ≤ 100, max 12; moduły `photo-drop`, `admin`. Błędy na polu `desktop`/`mobile`: `InvalidValue`, `TILES_OVERLAP`, `TOO_MANY_TILES`, `UNKNOWN_MODULE`.
- Moduły w `deniedModules`: `dashboard`, `photo-drop`.

**Administracja** (`/Identity/admin/users`, rola Administrator; `AdminUsersController.cs`, `Identity.Core/DTO/AdminDtos.cs`, `Identity.Application/Admin/AdminRequests.cs`)
- `GET ?query=&status=active|pending|blocked|deleted&role=User|Administrator&cursor=&limit=` (20, max 100) → `{ items, nextCursor, total, counts: { all, active, pending, blocked, deleted } }`; element `{ id, email, name, surname, initials, role, status, deniedModules, createdAt, lastSeenAt, deletedAt, purgeAt }`.
- `GET export?…` → CSV (UTF-8 z BOM, max 10 000). `GET {id}` → `AdminUserDto` (lista + `emailConfirmedAt, lastSignInAt, termsAcceptedAt, termsVersion, preferences, block { blockedAt, until, reason, showReason, blockedBy } | null`). `GET {id}/audit?cursor=&limit=` → `{ items: [{ id, action, details, actor | null, at }], nextCursor }`.
- `POST {id}/confirm-email` 204; `POST {id}/resend-confirmation` 204 / 409 `EMAIL_ALREADY_CONFIRMED` / 429; `PUT {id}/role { role }`; `PUT {id}/modules { deniedModules }`; `POST {id}/block { until | null, reason ≤ 500 | null, showReason }`; `DELETE {id}/block`; `DELETE {id}` 204 (miękko, 30 dni); `POST {id}/restore`; `POST bulk { action: confirm-email|block|unblock|delete|restore, ids (1–100), block? }` → `{ succeeded, failed: [{ id, code, reason }] }`.
- Kody: 404 `USER_NOT_FOUND`, 409 `CANNOT_MODIFY_YOURSELF`, 409 `LAST_ADMINISTRATOR`, 409 `USER_DELETED`, walidacja `INVALID_ROLE`, `INVALID_MODULE`, `DATE_IN_PAST`, `INVALID_ACTION`, `TOO_MANY_ITEMS`.

## FeatureFlags

`GET /FeatureFlags/GetFeatureFlags` (anonimowy) → `{ dashboard, management, photoDrop }` (bool). Brakująca flaga = wyłączona, więc zmiana nazwy psuje zgodność.

## Notification

(`NotificationController.cs`, DTO `Notification.Core/DTO`)
- `NotificationDto.type`: `update` | `admin`. `GET /Notification/public` (anonimowy, `Cache-Control: public, max-age=0, s-maxage=60`), `GET /Notification?filter=&cursor=` (strona), `GET unread-count`, `POST {id}/read`, `POST read-all?filter=`, `DELETE {id}`, `DELETE ?filter=` → `{ ids }`, `POST restore { ids (≤ 500) }` → `{ ids }`. Filtr `messages` = typ `admin`.
- Admin: `POST announcements { type: update|admin, title, text, link?, expiresAt?, sendEmail }`, `POST direct { recipientId, … }`, `POST direct/batch { recipientIds (1–500, bez powtórzeń), title, text, link?, sendEmail = true }` → 201 `{ batchId, sent, failed: [{ recipientId, code: "RECIPIENT_NOT_FOUND" }] }`, `GET admin/sent?type=update|admin|direct&query=&cursor=&limit=` (20, max 50), `DELETE announcements/{id}` 204. `link`: ścieżka `/app/...` albo URL `https` (`INVALID_LINK`).
- Hub `/Notification/hub?lang=pl|en` (goście też; zalogowany po ciasteczku): `notificationCreated`, `notificationStateChanged`, `notificationWithdrawn { id }`.
- Powiadomienia PhotoDrop (typ `admin`, PL): „Zbiórka »X« zamknięta automatycznie”, „N nowych zdjęć w »X«” (≤ 1/h, gdy `notifyOwner`), „Połączenie z chmurą w »X« nie działa”, „Mało miejsca w chmurze dla »X«”; `link` `/app/photo-drop/{id}`.

## PhotoDrop

**Organizator** (sesja + moduł `photo-drop`, inaczej 401/403; cudze wydarzenie 404 `EVENT_NOT_FOUND`; `Connections/EventsController.cs`, DTO `PhotoDrop.Core/DTO/PhotoDropDtos.cs`, żądania `PhotoDrop.Application/Requests/Requests.cs`)
- `GET /PhotoDrop/providers` → `[{ key: "google", name, enabled, freeQuotaHint }]` (tylko Google; dawne rekordy innych dostawców mają `provider: "unavailable"`).
- Połączenie (kreator, krok 2): `POST connections/google/start { returnTo?, eventId? }` → `{ authorizationUrl }`; powrót na `returnTo?pendingConnectionId=` albo `?error=ACCESS_DENIED|SCOPE_MISMATCH|ADMIN_CONSENT_REQUIRED|OAUTH_FAILED`. `GET/DELETE pending-connections/{id}`, `GET …/folders`, `PUT …/folder { mode: new|existing, folderId?, name (1–80, bez / \ : * ? " < > |) }`, `GET …/quota`.
- Test (obowiązkowy): `POST …/test { size? }` → `{ testId, steps, browserUpload | null, result | null }`; `PUT …/test/{testId}/chunks?offset=`; `POST …/test/{testId}/complete { browserOk, durationMs? }` → `TestResultDto`. 409 `FOLDER_REQUIRED`, 404 `TEST_NOT_FOUND`, 429 (6 / 10 min). Kroki `auth, folder, serverWrite, browserUpload, verify, cleanup, quota` ze statusem `ok|fail|warn|skipped`.
- Wydarzenia: `GET events?status=active|closed|archived&q=&cursor=&limit=` (20, max 50) → `{ items, nextCursor, counts }`; `POST events` (`CreatePhotoEventRequest { name 1–80, eventDate?, organizerLabel? ≤ 60, greeting? ≤ 500, pendingConnectionId, rules }`) → 201 (409 `CONNECTION_NOT_TESTED`); `rules { closesAt?, guestNameMode: none|optional|required, perDeviceLimit? 1–10000, allowVideos, pin? 4–6 cyfr, notifyOwner, keepPin }`; `GET/PUT/DELETE events/{id}`; `POST …/close { archive? }`, `…/reopen { pendingConnectionId, closesAt? }`, `…/archive`, `…/restore`, `…/rotate-code`; `PUT …/storage { pendingConnectionId }` + `…/storage/test*`; `PUT/DELETE …/cover` (JPG/PNG ≤ 5 MB, `INVALID_COVER`). 409 `INVALID_EVENT_STATE`, 409 `EVENT_ARCHIVED`, 400 `CLOSES_AT_IN_PAST`, `INVALID_PIN_FORMAT`.
- Zdjęcia: `GET …/uploads?cursor=&limit=` (24, max 100), `GET …/uploads/{uploadId}/thumbnail`, `DELETE …/uploads/{uploadId}`, `GET …/stats`. Kafelek: `GET /PhotoDrop/summary` → `{ activeEvents, photosTotal, photosToday, events (≤ 3) }`.
- Błędy chmury: 502 z kodem (`TOKEN_INVALID`, `SCOPE_MISMATCH`, `ADMIN_POLICY`, `STORAGE_FULL`, `FOLDER_FAILED`, `STORAGE_FAILED`).

**Gość** (anonimowo, `GuestController.cs`; `deviceId` = losowy GUID w `localStorage`)
- `GET /PhotoDrop/e/{code}` → `{ name, eventDate, organizerLabel, greeting, hasCover, guestNameMode, requiresPin, limits: { perDevice, maxPhotoBytes, maxVideoBytes, accept }, closesAt }`; 404 `EVENT_NOT_FOUND`, 410 `EVENT_CLOSED { eventName }`, 503 `STORAGE_UNAVAILABLE { eventName }`. `GET …/cover`.
- `POST …/pin { pin, deviceId }` → `{ pinToken, expiresAt }`; 401 `INVALID_PIN { attemptsLeft }`; 429 po 5 złych próbach na urządzenie albo 30 na IP w wydarzeniu.
- `GET …/devices/{deviceId}` → `{ uploadedCount, remaining | null }`.
- `POST …/uploads { fileName, mimeType, size, deviceId, guestName? ≤ 60, pinToken? }` → `{ uploadId, mode: "direct", uploadUrl, method, headers, chunkSize }`; kawałki `PUT uploadUrl` z `Content-Range` (308 + `Range` przy wznawianiu); `POST …/uploads/{id}/complete { deviceId }` → `{ status, uploadedCount, remaining }`; `POST …/abort { deviceId }` 204; `GET …/uploads/{id}/progress?deviceId=`.
- Kody: 401 `PIN_REQUIRED`/`INVALID_PIN`, 400 `GUEST_NAME_REQUIRED`, `FILE_TYPE_NOT_ALLOWED`, `FILE_TOO_LARGE`, 403 `DEVICE_LIMIT_REACHED`, 404 `UPLOAD_NOT_FOUND`, 409 `UPLOAD_NOT_FINISHED`, 422 `UPLOAD_REJECTED { rejectReason: type|size|folder }`, 429.

**Tylko Development:** `useFake` (`/PhotoDrop/dev/fake-oauth/google/authorize`, `/PhotoDrop/dev/fake-storage/{session}`); poza `Development` serwis nie startuje z `useFake`.

## Ciasteczka backendu (do tabeli cookies we frontendzie)

`token` (JWT, 15 min), `refresh_token` (`Path=/Identity`, 1 d / 30 d), `__Host-frtech-google` (przepływ logowania Google, 10 min). Wszystkie niezbędne.
