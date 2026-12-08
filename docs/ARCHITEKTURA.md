# FR-TECH (repo MyApp): jak działa aplikacja

Stan na 2026-12-07. Jedno miejsce z obowiązującym opisem systemu: co jest w produkcie, jak działają sesja, uprawnienia, moduły i bezpieczeństwo, oraz decyzje, które nadal obowiązują. Szczegóły endpointów: `.claude/handoff/KONTRAKT.md` i Swagger serwisu (tylko `Development`). Zrealizowane specyfikacje, z których to pochodzi (kod odwołuje się do nich po nazwie, np. „PULPIT-ZBIORKA-ZDJEC § 2.2”, „ADMIN-PANEL D2”, „D-S1”): [archiwum/](archiwum/).

## 1. Zakres produktu

| Obszar | Jest | Czego celowo nie ma |
|---|---|---|
| Strony publiczne | `/` (landing), `/cv`, `/terms` (regulamin, `#privacy`, `#cookies`), baner cookies | formularze „Wyślij pomysł” i kontakt `/cv` wysyłają tylko komunikat (odłożone, czekają na decyzję) |
| Konto | rejestracja (imię, nazwisko, e-mail, hasło 8–128 z cyfrą, zgoda), potwierdzenie e-maila, reset hasła, logowanie hasłem i Google, „Zapamiętaj mnie”, preferencje (motyw, język, maile), wypisanie `/unsubscribe` | samodzielnego usuwania konta (na prośbę e-mailem), zmiany hasła z poziomu profilu |
| Panel `/app` | **Pulpit** (kafelki), **Zbiórka zdjęć** (PhotoDrop), **Administracja** (rola Administrator + flaga `management`) | modułów Projekty, Wiadomości, Kalendarz, Pliki, Ustawienia (usunięte 2026-12-06) |
| Dzwonek | aktualizacje aplikacji i komunikaty administratora (publiczne i do wybranych), na żywo przez SignalR, maile o powiadomieniach | wiadomości użytkownik → użytkownik |
| Strona gościa | `/e/:code`: wysyłka zdjęć bez konta, opcjonalny PIN i imię | dzwonka i navbara aplikacji |

Nową funkcję dopisuje się do tej tabeli i do rejestru modułów (`APP_MODULES` we frontendzie, `ModuleKeys` w Identity), nie jako pusty szablon.

## 2. Serwisy

| Serwis | Rola | Baza |
|---|---|---|
| Gateway | YARP, jedyne wejście z zewnątrz: CORS (dokładne originy), limity per IP, blokada `*/internal/*`, cache odpowiedzi publicznych (Redis) | – |
| Identity | konta, sesja (JWT + refresh token), logowanie Google, preferencje, pulpit, administracja użytkownikami, audyt | `FrTechIdentity` |
| ActionTokens | jednorazowe/czasowe tokeny akcji (potwierdzenie e-maila, reset, wypisanie); tylko wewnętrzny | `FrTechActionTokens` |
| Mailer | wysyłka maili wyłącznie przez RabbitMQ (szablony Handlebars PL/EN, MailKit; dev: `.eml` w katalogu) | `FrTechMailer` (outbox/inbox) |
| Notification | dzwonek (REST + hub `/Notification/hub`), ogłoszenia i wysyłki admina, maile o powiadomieniach | `FrTechNotification` |
| PhotoDrop | Zbiórka zdjęć: wydarzenia, połączenie z Dyskiem Google per wydarzenie, strona gościa | `FrTechPhotoDrop` |
| FeatureFlags | globalne flagi z konfiguracji: `dashboard`, `management`, `photoDrop` | – |

Każdy serwis: warstwy Api / Application / Core / Infrastructure, własne CQRS (`ICommandHandler`, `IQueryHandler`, Scrutor), FluentValidation przez wspólny `ValidationFilter`, błędy `{ code, reason[, errors] }` PL/EN z `Accept-Language`. Zasady kodu: skill `backend-architecture`.

Ruch z przeglądarki: `web` (nginx, ten sam origin) → Gateway → serwis. Wywołania między serwisami: HTTP po adresach wewnętrznych z `RoutesConfiguration` (JWT polityki `Internal`) albo RabbitMQ/MassTransit z EF outbox/inbox.

## 3. Sesja i uprawnienia

- **Token dostępu**: JWT w ciasteczku `token` (HttpOnly, Secure, SameSite=Lax), 15 min (D-S1). Claimy: id, rola, `denied_module` (po jednym na odebrany moduł), `access_stamp`.
- **Refresh token**: ciasteczko `refresh_token` (`Path=/Identity`), w bazie tylko SHA-256. Bez „Zapamiętaj mnie”: ciasteczko sesyjne i 24 h; z nim 30 dni przesuwane, twardy limit 90 dni. Rotacja przy każdym odświeżeniu, rodzina (`FamilyId`) = jedno logowanie na jednym urządzeniu; ponowne użycie zastąpionego tokenu po 30 s okresu łaski unieważnia rodzinę. Reset hasła, blokada i usunięcie konta unieważniają wszystkie sesje.
- **Limit logowania** (D-S3): 5 nieudanych prób w 15 min na adres (także nieistniejący) → 5 min blokady (429 `TOO_MANY_ATTEMPTS`). Niezależnie Gateway: 20 prób logowania/min/IP.
- **Natychmiastowe odebranie dostępu** (ADMIN-PANEL D2): zmiana roli, modułów, blokada lub usunięcie publikuje `UserAccessChanged` (RabbitMQ); każdy serwis z polityką `External` trzyma rejestr stempli (`AccessStampRegistry`, kolejka per instancja) i odrzuca starsze tokeny (401). Frontend na 401 raz woła `IsAuthorized` (wydaje nowy token) i powtarza żądanie.
- **Role** (D1): `User`, `Administrator`. Pierwszy admin z `AdministrationConfiguration.BootstrapAdministratorEmails` (tylko potwierdzony adres). Nie można zmienić roli, zablokować ani usunąć siebie ani ostatniego administratora.
- **Token wewnętrzny**: osobny klucz (`InternalAuthorizationConfiguration`), krótki, z claimem `token_use=internal`, który wymusza polityka `Internal`. Endpointy `internal/` nie są osiągalne przez Gateway.
- **Logowanie Google**: stan + PKCE w chronionym ciasteczku `__Host-frtech-google` (Data Protection, 10 min). Konto Google przypisane do jednego konta FR-TECH (`GoogleSubject`); adresy spoza Gmaila/Workspace nie tworzą ani nie łączą konta automatycznie.

Ustawienia konta są dostępne pod `/app/settings` w zakładkach Profil, Bezpieczeństwo i Konto. Identity obsługuje zmianę adresu z potwierdzeniem mailowym, hasło, TOTP, jednorazowe kody zapasowe, odłączenie Google i aktywne sesje. Sekret TOTP jest szyfrowany przez Data Protection z kluczami w bazie Identity. Odwołanie sesji usuwa możliwość odnowienia rodziny tokenów i publikuje `UserAccessChanged` po zmianie `AccessStamp`.

Dezaktywacja oraz oczekiwanie na usunięcie blokują bieżące sesje. Identity publikuje `UserAccountSuspended`, a PhotoDrop ukrywa strony gości zawieszonego organizatora do czasu reaktywacji. Usunięcie własnego konta ma 30-dniowy okres przywracania.

## 4. Pulpit

- Układ kafelków na koncie: `GET/PUT /Identity/Dashboard`, siatka desktop 4 kolumny / mobile 2, `h` 1–3, max 12 kafelków, wersjonowanie optymistyczne (409 `DASHBOARD_CONFLICT`). Kafelki modułów: `photo-drop`, `admin`.
- Własna siatka na CSS grid + Angular CDK (PULPIT D7), kopia układu w `localStorage` (`fr-dashboard:{userId}`, kategoria funkcjonalna cookies).

## 5. Zbiórka zdjęć (PhotoDrop)

- **Osobny serwis i baza** (dużo anonimowego ruchu, zaszyfrowane tokeny Google: najbardziej wrażliwe dane). Na produkcji osobny użytkownik bazy z dostępem tylko do niej (PULPIT D3).
- **Cykl wydarzenia:** `active` → `closed` (ręcznie albo `closesAt`) → `archived`; `reopen` wymaga nowego, przetestowanego połączenia. Połączenie z Dyskiem jest **per wydarzenie**: z kreatora (`PendingConnection`, 24 h) przechodzi do wydarzenia (`EventStorage`), po zamknięciu + 30 min token jest kasowany i unieważniany. Obowiązkowy test połączenia przed utworzeniem wydarzenia, raz dziennie kontrola zdrowia.
- **Dostęp do Dysku:** tylko `drive.file` (pliki i foldery utworzone przez FR-TECH), folder `FR-TECH Zbiórki/{nazwa}`; szerszy zakres → `SCOPE_MISMATCH`. Refresh token AES-256-GCM z `KeyId` (rotacja), access token ≤ 55 min w Redis.
- **Wysyłka gościa (PULPIT D1, wariant A):** przeglądarka wysyła plik prosto do Google sesją wznawialną (URL sesji tylko w pamięci klienta, `credentials: omit`, nie logowany). Po `complete` serwer sprawdza rozmiar, typ (sygnatura pliku) i folder; niezgodny plik jest usuwany (422 `UPLOAD_REJECTED`). Zdjęć nie zapisujemy u siebie; miniatury i okładka są strumieniowane z chmury i wysyłane tylko jako obrazy rastrowe.
- **Ochrona gościa:** kod 10 znaków Crockford base32 (~2^50, CSPRNG), limity per IP (odczyt 60/min, wysyłki 120/min, nieznane kody 20/min), na wydarzenie (2000/h) i na urządzenie (`perDeviceLimit`). PIN: PBKDF2-SHA256 100k, 5 złych prób na urządzenie i 30 na IP w wydarzeniu → 15 min blokady, `pinToken` HMAC związany z wydarzeniem i urządzeniem, 12 h. IP klienta z `X-Forwarded-For` ustawionego przez Gateway (zaufane tylko sieci prywatne).
- **Dane gości:** bez kont i e-maili, imię opcjonalne, IP tylko w licznikach limitów (TTL). Dane gości zostają do usunięcia wydarzenia (D6). EXIF/GPS zostaje w pliku (D2). Filmy wyłączone domyślnie, ≤ 500 MB (D4). Strona gościa bez dzwonka (D8).
- **Zadania w tle** z `pg_try_advisory_lock` (jedna instancja): auto-zamykanie, zbiorcze powiadomienia (raz na godzinę na wydarzenie), sprzątanie wysyłek `pending` > 24 h, kasowanie tokenów po zamknięciu, kasowanie nieużytych połączeń, kontrola zdrowia.
- Konfiguracja Google lokalnie i na produkcji: [KONFIGURACJA-CHMUR.md](KONFIGURACJA-CHMUR.md).

## 6. Administracja

- Panel `/app/admin`: lista użytkowników z filtrami i CSV (formuły neutralizowane), szczegóły z audytem, ręczne potwierdzenie konta, ponowna wysyłka potwierdzenia, rola, moduły per osoba, blokada (do daty lub bezterminowo, z powodem widocznym opcjonalnie), usunięcie miękkie z 30-dniową retencją i przywróceniem (D3), akcje zbiorcze (do 100).
- Komunikaty: ogłoszenia publiczne (`update`/`admin`, z wygaśnięciem i wycofaniem) oraz wysyłki do wybranych (do 500), z mailem opcjonalnie; lista wysłanych ze statusami.
- Maile do użytkownika o blokadzie, odblokowaniu i zmianie roli (D4).

## 7. Maile i tokeny akcji

- Identity publikuje `SendAccountEmail` (outbox); konsument w tle wydaje token w ActionTokens i wysyła polecenie do Mailera. Odpowiedź API nie czeka na Mailera; cooldown 1 min na konto. `ConfirmEmail` i `ResetPassword`: zmiana i zużycie tokenu w jednej transakcji.
- Wypisanie: `POST /Identity/Unsubscribe { token }` (nie GET, bo skanery linków otwierają GET); token wielokrotny 60 dni.
- Szablony maili to kopia z designu (`frontend/.fr-tech-design/emails` → `Mailer.Infrastructure/Mailbox/Templates`), wartości wstawiane z escapowaniem HTML.

## 8. Frontend

Nx + Angular 22 (zoneless, signals, Signal Forms), TanStack Query, NgRx SignalStore, Zod Mini (kontrakty i formularze, limity jak w backendzie), Transloco, zard/ui + Tailwind 4. Każda trasa ma guard (`publicGuard`, `guestGuard`, `authGuard`, `featureGuard`). Zalogowany zawsze trafia z `/`, `/login`, `/register` na `/app/dashboard`. Flagi pobierane przy starcie razem z sesją; brak backendu = `dashboard` włączony, reszta wyłączona. Każdy nowy klucz w przeglądarce = wiersz w tabeli cookies (`legal-content.ts`). Szczegóły: `frontend/.claude/CLAUDE.md`.

## 9. Infrastruktura

- Lokalnie: `deploy/local` (Postgres 17, RabbitMQ 4, Redis 8, profil `apps` z obrazami `fr-tech/*:local`, web na :8080, Gateway na :5080). Rider (wariant A) i Docker (wariant B) używają tych samych baz `FrTech*`; nie uruchamiać obu naraz. [URUCHOMIENIE-LOKALNE.md](../URUCHOMIENIE-LOKALNE.md).
- Produkcja: obrazy z GHCR (workflow „Publish Services” na `prod`), Portainer + Watchtower, konfiguracja montowana z hosta. [WDROZENIE-PRODUKCJA.md](WDROZENIE-PRODUKCJA.md).
- Bezpieczeństwo i plan usprawnień: [AUDYT-BEZPIECZENSTWA.md](AUDYT-BEZPIECZENSTWA.md).
