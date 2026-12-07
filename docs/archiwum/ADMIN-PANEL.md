# Panel administratora: specyfikacja dla backendu i frontendu

Stan: **propozycja z 2026-12-06** (sesja projektowa z użytkownikiem). Kontrakt staje się obowiązujący dopiero, gdy backend wpisze go do `HANDOFF.md` → „Zmiany kontraktu” (zasada z HANDOFF: źródło prawdy to kod C#).
Tablica statusów: `HANDOFF.md` → wiersze „Admin: …”. Otwarte decyzje: § 7 (dopóki nie zapadną, obowiązują wartości domyślne opisane przy każdej z nich).

## 0. Projekt graficzny

- Kanwa: **https://claude.ai/artifact/5eHb5Gtm7yc9MMjM1gE6iD** („FR-TECH – Panel administratora”, prywatna u użytkownika; poproś go o link, jeśli nie masz dostępu).
- To **osobna kanwa**, nie część `frontend/.fr-tech-design/` (ten folder jest nadpisywany z kanwy projektanta). Teksty, kolory i układ bierz z niej, kolory zawsze przez tokeny motywu. Gdy projektant przeniesie ekrany na swoją kanwę, wygrywa `.fr-tech-design`.
- Ekrany (artboardy):

| Artboard | Trasa frontendu | Co pokazuje |
|---|---|---|
| `Main` | `/app/admin` | pulpit admina: 3 szybkie akcje, „Ostatnio wysłane”, „Kto co zobaczy” |
| `MegaMenu`, `TopNav` | górny pasek panelu | przycisk „Administracja” z mega menu (Komunikacja / Użytkownicy i system / Szybka akcja) |
| `Compose` | `/app/admin/messages/new` | kreator: rodzaj, odbiorcy, tytuł, treść, link, „Widoczne do”, e-mail, podgląd w dzwonku, potwierdzenie, wynik (także częściowa porażka) |
| `History` | `/app/admin/sent` | wysłane: zakładki, wyszukiwarka, tabela, „Wycofaj” |
| `Users` | `/app/admin/users` | lista: zakładki statusu z licznikami, szukaj, filtr roli, **przycisk „Potwierdź konto” w wierszu niepotwierdzonego konta**, baner „N konta czekają na potwierdzenie” z „Potwierdź wszystkie”, zaznaczanie i akcje zbiorcze, menu wiersza, dialog usuwania |
| `UserDetail` | `/app/admin/users/:id` | nagłówek, banery (niepotwierdzony / zablokowany), Rola, Dostęp do modułów, Konto, Blokada, Usunięcie, Aktywność, Historia zmian (tweak `status` pokazuje 3 stany) |
| `MobileMenu`, `ComposeMobile`, `UsersMobile`, `UserDetailMobile` | jw. na 390 px | akordeon „Administracja” w arkuszu menu; kreator w jednej kolumnie; lista kart z filtrami w siatce 2×2 (**bez przewijania w poziomie**), „Potwierdź konto” na karcie, akcje w dolnym arkuszu; szczegóły w jednej kolumnie, pasek „Zapisz zmiany” przy zmianach, potwierdzenia w dolnym arkuszu |

## 1. Role i uprawnienia

> **Od 2026-12-06 (D1):** tylko `User` i `Administrator`; kolumna „Moderator” i polityka `Staff` poniżej są nieaktualne (wszystko w panelu = Administrator).

Role (`UserRoleDictionary`: `User`, `Administrator`, jedna na konto, w claimie `ClaimTypes.Role` JWT).

| Akcja | User | Moderator | Administrator |
|---|---|---|---|
| widzi „Administracja” (navbar, sidebar, `/app/admin/**`) | – | ✓ | ✓ |
| lista i szczegóły użytkowników | – | ✓ | ✓ |
| ręczne potwierdzenie e-maila, ponowny link | – | ✓ | ✓ |
| wiadomość do wybranych (`direct`) | – | ✓ | ✓ |
| aktualizacja / ogłoszenie dla wszystkich, wycofanie | – | – | ✓ |
| zmiana roli, dostęp do modułów, blokada, usunięcie | – | – | ✓ |

Polityki: istniejąca `AuthPolicies.Admin` (Administrator) + **nowa `AuthPolicies.Staff`** (Administrator lub Moderator). Uprawnienia Moderatora to propozycja (decyzja D1).

Zabezpieczenia (backend wymusza, frontend tylko wyszarza):
- nie można zmienić własnej roli, zablokować ani usunąć siebie (`CANNOT_MODIFY_YOURSELF`, 409),
- nie można odebrać roli, zablokować ani usunąć **ostatniego** aktywnego administratora (`LAST_ADMINISTRATOR`, 409).

## 2. Moduły i dostęp per użytkownik

Dziś flagi są tylko globalne (`FeatureFlagsConfiguration`: dashboard, finance, management, marketplace). Dochodzi **odebranie dostępu konkretnej osobie**.

- **Dziś istnieje tylko jeden moduł: Pulpit** (`dashboard`, flaga `FeatureFlags.dashboard`, panel `/app`). Pozycje sidebaru Projekty, Wiadomości, Kalendarz, Pliki i Ustawienia to puste strony-szablony, a flagi `finance`, `management` i `marketplace` nie mają jeszcze ekranów, więc **nie pokazujemy ich w panelu admina** (decyzja użytkownika 2026-12-06: makieta i panel nie mogą sugerować funkcji, których nie ma). Kolejne klucze dochodzą razem z prawdziwymi modułami. Preferencje (`/app/preferences`) nie podlegają blokadzie.
- Odebrany `dashboard` działa jak wyłączona flaga dla tej osoby: po zalogowaniu zostaje na stronie startowej, bez „Pulpitu” (to samo zachowanie co przy globalnej fladze, HANDOFF „Decyzje” 2026-12-06).
- Model: lista **odebranych** modułów (`deniedModules`). Nowy moduł jest domyślnie dostępny dla wszystkich.
- Efektywny dostęp na froncie: `flaga globalna włączona` (lub moduł bez flagi) **i** `klucz ∉ deniedModules`. Moduł wyłączony globalnie pokazuje się w panelu jako przełącznik nieaktywny z opisem „Wyłączony dla wszystkich (feature flaga)”.
- Backend: każde API modułu (gdy powstanie) sprawdza dostęp tak samo; do tego czasu ochrona jest w menu i guardach frontendu (frontend nie jest zabezpieczeniem, więc przy pierwszym API modułu trzeba dodać sprawdzenie po stronie serwera, np. claim `denied_modules` w JWT albo wspólny filtr w `Shared`).

## 3. Kontrakt backendu (propozycja)

Format błędów jak dotąd: `{ code, reason }` / `VALIDATION_FAILED` z `errors`; `reason` po `Accept-Language`. JSON camelCase, daty UTC ISO 8601.

### 3.1 Identity: sesja

**`IdentityDto`** (SignUp, SignIn, IsAuthorized) dostaje dwa pola (zmiana zgodna wstecz):
```
{ id, email, name, surname, preferences,
  role: "User" | "Administrator",
  deniedModules: string[] }
```
- **Blokada przy logowaniu**: `SignIn` zablokowanego → **403 `ACCOUNT_BLOCKED`**, body `{ code, reason, blockedUntil: string|null, blockReason: string|null }` (`blockReason` tylko gdy admin zaznaczył „Pokaż powód”; `blockedUntil: null` = bezterminowo).
- **`IsAuthorized`**: dla zablokowanego czyści cookie i zwraca 403 `ACCOUNT_BLOCKED`; dla usuniętego 401. Gdy rola lub `deniedModules` zmieniły się od wydania tokenu, **wydaje nowy JWT** (aktualny claim roli), żeby zmiana działała bez ponownego logowania. Wystarczy porównać rolę z bazy z claimem albo dodać `AccessStamp` (Guid zmieniany przy każdej zmianie roli, blokady czy modułów, zapisywany w claimie).
- JWT żyje do 1 h (`ExternalAuthorizationConfiguration.Expiry`), więc bez dodatkowego mechanizmu zablokowany lub zdegradowany użytkownik może działać do godziny na starym tokenie w innych serwisach. Decyzja D2.

### 3.2 Identity: administracja użytkownikami (`/Identity/admin/users`, nowy kontroler)

| Metoda | Ścieżka | Polityka | Request | Odpowiedź |
|---|---|---|---|---|
| GET | `/Identity/admin/users` | Staff | query: `query?` (imię, nazwisko, e-mail, contains, bez wielkości liter), `status?` = `active\|pending\|blocked`, `role?`, `cursor?`, `limit?` (domyślnie 20, max 100) | `AdminUserPageDto` |
| GET | `/Identity/admin/users/{id}` | Staff | – | `AdminUserDto` |
| POST | `/Identity/admin/users/{id}/confirm-email` | Staff | – | 204; już potwierdzony → 204 (idempotentnie) |
| POST | `/Identity/admin/users/{id}/resend-confirmation` | Staff | – | 204; już potwierdzony → 409 `EMAIL_ALREADY_CONFIRMED`; cooldown tokenu → 429 `TOO_MANY_ATTEMPTS` + `Retry-After` |
| PUT | `/Identity/admin/users/{id}/role` | Admin | `{ role }` | `AdminUserDto`; 409 `CANNOT_MODIFY_YOURSELF`, `LAST_ADMINISTRATOR` |
| PUT | `/Identity/admin/users/{id}/modules` | Admin | `{ deniedModules: string[] }` (pełna lista; dziś dozwolony tylko `dashboard`, nieznany klucz → 400 `InvalidValue`) | `AdminUserDto` |
| POST | `/Identity/admin/users/{id}/block` | Admin | `{ until: string\|null, reason: string\|null (≤500), showReason: bool }`; `until` w przyszłości | `AdminUserDto`; 409 jw. |
| DELETE | `/Identity/admin/users/{id}/block` | Admin | – | `AdminUserDto` |
| DELETE | `/Identity/admin/users/{id}` | Admin | – | 204; 409 jw. |
| POST | `/Identity/admin/users/bulk` | Staff/Admin wg akcji | `{ action: "confirm-email"\|"block"\|"unblock"\|"delete", ids: Guid[] (≤100), block?: {until, reason, showReason} }` | `{ succeeded: Guid[], failed: [{ id, code, reason }] }` (zawsze 200, porażki per osoba) |
| GET | `/Identity/admin/users/{id}/audit` | Staff | `cursor?`, `limit?` | `{ items: AuditEntryDto[], nextCursor }` |
| GET | `/Identity/admin/users/export` | Admin | jak lista, bez `cursor` | `text/csv` (opcjonalne, D5) |

Nieistniejący `{id}` → 404 `USER_NOT_FOUND`. Brak roli → 403 `FORBIDDEN`.

DTO:
```
AdminUserListItemDto { id, email, name, surname, initials, role,
                       status: "active"|"pending"|"blocked",
                       deniedModules: string[], createdAt, lastSeenAt: string|null }
AdminUserPageDto     { items: AdminUserListItemDto[], nextCursor: string|null,
                       total: number, counts: { all, active, pending, blocked } }
AdminUserDto         = AdminUserListItemDto + { emailConfirmedAt, lastSignInAt,
                       termsAcceptedAt, termsVersion,
                       preferences: { language, emailNotifications },   // tylko odczyt
                       block: null | { blockedAt, until, reason, showReason, blockedBy: { id, name } } }
AuditEntryDto        { id, action, details: object|null, actor: { id, name } | null (null = użytkownik/system), at }
```
`status`: `blocked` ma pierwszeństwo przed `pending`. `counts` liczone po `query` i `role`, bez `status` (zakładki pokazują liczby dla każdego statusu).
`action` w audycie: `account-created`, `email-confirmed`, `email-confirmed-by-admin`, `role-changed` (`{from,to}`), `modules-changed` (`{denied}`), `blocked` (`{until,reason}`), `unblocked`, `confirmation-resent`. Usunięcie konta kasuje też jego audyt; ślad usunięcia zostaje w logach serwera.

### 3.3 Identity: model danych (migracja)

- `_Identity`: `BlockedAt`, `BlockedUntil` (null przy `BlockedAt` = bezterminowo), `BlockReason`, `ShowBlockReason`, `BlockedById`, `LastSignInAt`, `LastSeenAt` (ustawiany w `IsAuthorized`, najwyżej raz na 5 min), opcjonalnie `AccessStamp`.
- Blokada wygasa sama: `BlockedUntil <= now` = konto aktywne (bez joba; ewentualne czyszczenie pól przy następnym logowaniu).
- Nowe tabele: `UserDeniedModules (UserId, Module)` PK złożony, kaskada; `AdminAuditEntries (Id v7, TargetUserId, ActorId?, Action, DetailsJson, At)` z indeksem `(TargetUserId, At desc)`.
- Indeksy pod listę: `lower(Name)`, `lower(Surname)` lub trigram (Postgres `pg_trgm`) dla `query`; `CreatedAt` pod kursor.

### 3.4 Zdarzenia (RabbitMQ)

- **`UserDeleted { UserId }`** (Identity → wszyscy): Notification usuwa osobiste powiadomienia odbiorcy i throttle e-maili; ActionTokens usuwa tokeny; Mailer nic. Konsumenci idempotentni.
- **`UserAccessChanged { UserId, Kind: role|modules|blocked|unblocked, AccessStamp }`**: na razie dla przyszłego mechanizmu z D2 i do rozłączenia SignalR (Notification może zamknąć połączenia huba zablokowanego).

### 3.5 Notification

| Metoda | Ścieżka | Polityka | Uwagi |
|---|---|---|---|
| POST | `/Notification/direct` | **Staff** (dziś Admin) | bez zmian w kształcie |
| POST | `/Notification/direct/batch` | Staff | `{ recipientIds: Guid[] (1–500, unikalne), title, text, link?, sendEmail }` → `{ batchId, sent: Guid[], failed: [{ recipientId, code }] }`, 201. Kody: `RECIPIENT_NOT_FOUND`. Walidacja jak `direct`. |
| GET | `/Notification/admin/sent` | Staff | `type?` = `update\|admin\|direct`, `query?` (tytuł), `cursor?`, `limit?` → `{ items: SentItemDto[], nextCursor }` |
| DELETE | `/Notification/announcements/{id}` | Admin | „Wycofaj”: usuwa publiczne ogłoszenie/aktualizację u wszystkich, SignalR `NotificationWithdrawn { id }`, 204; nie-publiczne → 404 |

```
SentItemDto { id, kind: "update"|"announcement"|"direct", title, createdAt,
              createdBy: { id, name } | null,
              audience: "everyone" | "users",
              recipients: { total, sent, failed, emailed } | null,   // tylko direct (paczka)
              expiresAt: string|null, withdrawn: bool,
              status: "active"|"expired"|"withdrawn"|"sent"|"partial" }
```
Model: `NotificationItem.BatchId?` (Guid) dla wiadomości z jednej wysyłki; historia grupuje po `BatchId` (pojedynczy `direct` = paczka z jednym odbiorcą). `emailed` = liczba e-maili faktycznie wysłanych (zgoda + throttle), żeby panel mógł pokazać „e-mail: 3”.
Nazwy autorów: Notification ma `IUserDirectory` (Identity internal), do listy użyj zapytania zbiorczego albo zapisuj `CreatedByName` przy tworzeniu.

## 4. Frontend: plan wdrożenia

Konwencje z `frontend/.claude/notes/DESIGN-SYNC.md` obowiązują (Transloco, Signal Forms + Zod Mini, ZardUI, tokeny, `apiErrorInterceptor`, guard na każdej trasie, bez `as const`).

- **Biblioteki**: `libs/admin/data-access` (`type:data-access`, `scope:admin`): `AdminUsersApi`, `AdminNotificationsApi`, schematy Zod **dopiero z wpisu w „Zmiany kontraktu”** (wcześniej mocki). `libs/admin/feature-admin` (`type:feature`, `scope:admin`): strony, i18n `src/i18n/{pl,en}.json` z tekstami z kanwy.
- **Trasy** (dzieci `/app` w dashboard shell), stałe w `APP_PATHS`: `admin` `/app/admin`, `adminCompose` `/app/admin/messages/new` (query `?type=update|announcement|direct`, żeby szybkie akcje i mega menu otwierały właściwy rodzaj), `adminSent` `/app/admin/sent`, `adminUsers` `/app/admin/users` (filtry w query: `status`, `role`, `q`), `adminUser` `/app/admin/users/:id`.
- **Guardy**: nowy `roleGuard(...roles)` na rodzicu `admin` (Staff); dzieci tylko dla Admina (`Compose` dla update/ogłoszenia, akcje w `UserDetail`) chowają lub wyszarzają kontrolki według roli. `moduleGuard(key)` = `featureGuard` + `!deniedModules.includes(key)`; dopisać do testu `app.routes.spec.ts`.
- **AuthStore**: `role`, `deniedModules`, computed `isStaff`, `isAdmin`, `hasModule(key)`. Sidebar ukrywa moduły bez dostępu i pokazuje sekcję „Administracja” (Panel administratora, Użytkownicy z licznikiem `counts.pending`, Nowa wiadomość, Wysłane) tylko dla Staff.
- **Navbar panelu**: „Pulpit”, **„Administracja ▾”** (tylko Staff), „O nas”, „Kontakt”. Mega menu: sprawdź w ZardUI odpowiednik (Navigation Menu / Popover / Dropdown) i nie zgaduj. Wymagania: `aria-expanded`, `aria-controls`, Esc i klik poza zamykają, fokus wraca na przycisk, strzałki/Tab po pozycjach. Pozycje „Wkrótce” (Feature flagi) jako nieaktywne z `aria-disabled`. Mobile: akordeon „Administracja” w arkuszu sidebaru (`MobileMenu`).
- **Kreator** (`Compose`): tytuł ≤120, treść ≤1000 z licznikami, link jak walidator backendu (`/…` bez `//` i `/\`, albo `https://`), `expiresAt` w przyszłości, odbiorcy przez `GET /Identity/admin/users?query=` z debounce 250 ms, max 500. Wysyłka: `direct/batch`; dopóki go nie ma, pętla po `direct` (równolegle max 4) i zbieranie porażek. Dialog potwierdzenia, potem ekran wyniku z listą porażek i „Spróbuj ponownie” tylko dla nich. Podgląd używa komponentu pozycji dzwonka (ikona i etykieta jak `label` z backendu: `update` → „Aktualizacja”, `admin` → „Administrator”).
- **Ręczne potwierdzenie konta** (wymóg użytkownika): w wierszu niepotwierdzonego konta widoczny przycisk „Potwierdź konto” (nie tylko w menu), w banerze „Potwierdź wszystkie” (`bulk` z `confirm-email` dla wszystkich `pending` z bieżącego filtra), to samo na kartach mobile i w szczegółach. Po sukcesie wiersz od razu zmienia status na „Aktywny”, licznik w sidebarze maleje.
- **Użytkownicy**: tabela w `overflow-x: auto`, zaznaczanie i pasek akcji zbiorczych (`bulk`), wynik z porażkami w snackbarze. Dialog usuwania proponuje „Zablokuj zamiast tego”. Na mobile karty (`UsersMobile`); zakładki statusu w siatce 2×2, nigdy przewijane w poziomie.
- **Szczegóły**: sekcje jak na kanwie (mobile: `UserDetailMobile`, zapis roli i dostępu jednym paskiem „Zapisz zmiany”); zmiana roli na Administratora i blokada przez AlertDialog; usunięcie dopiero po wpisaniu adresu e-mail; preferencje tylko do odczytu. Własne konto: kontrolki roli, blokady i usuwania wyłączone z podpowiedzią.
- **Logowanie**: obsłużyć 403 `ACCOUNT_BLOCKED`: komunikat w formularzu („Konto zablokowane do {data}” / „bezterminowo” + powód, jeśli przyszedł). Tego stanu nie ma na kanwie: zgłoś do „Uwagi do designu”, a do czasu makiety użyj stylu błędu formularza.
- **Na żywo**: po `NotificationWithdrawn` dzwonek usuwa pozycję (przy podpinaniu huba).

## 5. Kolejność prac (tickety)

Backend (B), frontend (F). Frontend może zacząć ekrany na mockach od razu, ale integrację robi po statusie B: done.

| # | Zadanie | Zależy od |
|---|---|---|
| B1 | `role` + `deniedModules` w `IdentityDto`, odświeżanie JWT w `IsAuthorized`, polityka `Staff` | – |
| B2 | lista i szczegóły użytkowników (+ `LastSignInAt`, `LastSeenAt`) | B1 |
| B3 | ręczne potwierdzenie e-maila, ponowny link | B2 |
| B4 | zmiana roli z zabezpieczeniami | B2 |
| B5 | dostęp do modułów (`UserDeniedModules`) | B2 |
| B6 | blokada/odblokowanie, 403 przy `SignIn`/`IsAuthorized` | B2 |
| B7 | usunięcie konta + `UserDeleted` i konsumenci | B2 |
| B8 | dziennik zmian (audyt) + akcje zbiorcze | B3–B7 |
| B9 | Notification: `Staff` na `direct`, `direct/batch`, `admin/sent`, wycofanie | – |
| B10 | eksport CSV (opcjonalnie) | B2 |
| F1 | AuthStore (rola, moduły), `roleGuard`, `moduleGuard`, sekcja w sidebarze | B1 (mock wcześniej) |
| F2 | „Administracja” w navbarze (mega menu) + akordeon mobile | F1 |
| F3 | `/app/admin` (pulpit) | F1 |
| F4 | kreator + podgląd + wynik | F1, B9 |
| F5 | wysłane | B9 |
| F6 | lista użytkowników | B2 |
| F7 | szczegóły użytkownika | B3–B8 |
| F8 | `ACCOUNT_BLOCKED` przy logowaniu | B6 |

Po każdym etapie: backend dopisuje wpis do „Zmiany kontraktu” i status B; frontend odhacza F (zasady z HANDOFF).

## 6. Testy, które muszą powstać

- Backend: zabezpieczenia `CANNOT_MODIFY_YOURSELF` i `LAST_ADMINISTRATOR` (rola, blokada, usunięcie, bulk), blokada wygasa w czasie (`TimeProvider`), `SignIn` zablokowanego, `status` z pierwszeństwem `blocked`, `counts`, kursor, polityki (User → 403, Moderator → 403 na akcjach Admina), batch z częścią nieistniejących odbiorców, konsument `UserDeleted` idempotentny.
- Frontend: guardy (`roleGuard`, `moduleGuard`) i `app.routes.spec.ts`, sidebar ukrywa moduły z `deniedModules`, licznik znaków i walidacja linku, wynik częściowej wysyłki, dialog usuwania wymaga e-maila, mega menu z klawiatury (Esc, fokus), widoki 390/768/1440 px w obu motywach.

## 7. Decyzje (rozstrzygnięte 2026-12-06)

- **D1** Tylko role `User` i `Administrator`; Moderator usunięty z systemu (migracja `AdminPanel` przenosi ewentualnych moderatorów do `User`). Wszystko w panelu tylko dla Administratora; tabela § 1 w części „Moderator” nieaktualna.
- **D2** Natychmiast we wszystkich serwisach: claim `access_stamp` w JWT, rejestr w `Shared` (`AddAccessRevocation`) karmiony zdarzeniem `UserAccessChanged`; stary token → 401, `IsAuthorized` wydaje nowy.
- **D3** Usuwanie miękkie, retencja 30 dni, potem job kasuje konto i publikuje `UserDeleted` (Notification sprząta dane). Status `deleted`, akcja `restore`.
- **D4** E-maile o blokadzie, odblokowaniu i zmianie roli (Mailer `AccountNoticeEmail`, szablon `base`, PL/EN).
- **D5** Eksport CSV w pierwszej wersji (`GET admin/users/export`).
- **D6** Panel wymaga roli `Administrator` **i** flagi `management`.

Obowiązujący kontrakt: HANDOFF „Zmiany kontraktu”, wpis 2026-12-06 „panel administratora” (wygrywa z § 3 tego pliku).
