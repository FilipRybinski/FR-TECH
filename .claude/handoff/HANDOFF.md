# HANDOFF: wspólna tablica backendu i frontendu

Jedyne miejsce, w którym agent backendowy (sesje w `Y:\MyApp`) i frontendowy (sesje w `Y:\MyApp\frontend`) przekazują sobie pracę. Czytaj na początku każdego zadania z makiety, aktualizuj na końcu.

- **Bieżący kontrakt API:** [KONTRAKT.md](KONTRAKT.md) (stan obecny, per serwis). Tu tylko zmiany, których druga strona jeszcze nie wdrożyła.
- **Jak działa aplikacja i decyzje projektowe:** [docs/ARCHITEKTURA.md](../../docs/ARCHITEKTURA.md). Zrealizowane specyfikacje (ADMIN-PANEL, PULPIT-ZBIORKA-ZDJEC, PORZADKI-I-SESJA, GOOGLE-IDENTITY-PHOTODROP): `docs/archiwum/`.
- Sprzątane 2026-12-07: zakończone wiersze tablicy i wpisy kontraktu z F: done usunięte (treść w KONTRAKT.md, przebieg w `.claude/notes/HISTORIA.md`).

## Przepływ

```
kanwa (projektant)
  ├─► frontend/.fr-tech-design/      (SPEC, CHANGELOG, makiety)    ┐ nadpisywane automatycznie:
  └─► microservices/.fr-tech-backend/ (BACKEND-FR-TECH, CHANGELOG) ┘ NIE edytować, poprawki → „Uwagi do designu”
        │
        ▼
1. BACKEND  (skill `backend-sync`): wdraża, wpisuje zmianę do „Zmiany kontraktu”, ustawia status B na tablicy
        │
        ▼
2. FRONTEND (skill `design-sync`): wdraża ekran na kontrakcie z tego pliku, ustawia status F
        │
        ▼
3. Po F: done backend przenosi wpis do KONTRAKT.md i usuwa go stąd razem z wierszem tablicy.
```

- **Kolejność:** backend przed frontendem. Frontend może zacząć na mocku; schemat Zod generuje z OpenAPI (`npm run api:generate`) po zmianie backendu.
- **Źródło prawdy dla API:** kod backendu (rekordy C#), streszczony w KONTRAKT.md i we wpisach niżej. Gdy SPEC albo BACKEND-FR-TECH mówi co innego, wygrywa ten plik, a rozbieżność trafia do „Uwagi do designu”.
- **Decyzje użytkownika** wspólne dla obu stron: „Decyzje” niżej (i ARCHITEKTURA, gdy zmieniają działanie systemu). Tylko frontendowe: `frontend/.claude/notes/DESIGN-SYNC.md`, tylko backendowe: `.claude/notes/BACKEND-SYNC.md`.
- **Wiadomość do drugiej sesji** (`SendMessage`) to tylko powiadomienie: treść zawsze tutaj.
- Status: `—` nie dotyczy, `todo`, `w toku (sesja)`, `done (data)`, `blokada: powód`.

## Tablica (tylko otwarte)

| Funkcja                                                                          | B (backend)       | F (frontend)      | Uwagi                                                                                                               |
| -------------------------------------------------------------------------------- | ----------------- | ----------------- | ------------------------------------------------------------------------------------------------------------------- |
| Formularze „Wyślij pomysł”, kontakt `/cv`                                        | blokada: odłożone | — (bez backendu)  | decyzja użytkownika 2026-12-05: nie robić, mogą się zmienić; przypominać po zadaniach                               |
| Aplikacja mobilna: CORS Capacitora w Gateway                                     | todo              | —                 | `capacitor://localhost` (`https://localhost` już jest), nagłówki SignalR `X-Requested-With`, `X-SignalR-User-Agent` |
| PhotoDrop i logowanie Google na prawdziwym Google                                | done              | done              | kontrola na żywo w `deploy/local` po stronie użytkownika                                                            |
| Ustawienia konta i rozmiar tekstu (`docs/USTAWIENIA-KONTA.md`, paczki 1–9 z § 6) | done (2026-12-08) | done (2026-12-08) | makiety `docs/design/ustawienia-konta/index.html`; kontrakt per paczka w „Zmiany kontraktu”                         |

## Zmiany kontraktu

Najnowsze na górze. Pisze backend: endpoint, kształt request/response (ścieżka do rekordu C#), kody błędów, czy psuje zgodność. Frontend odhacza `F: done`; potem backend przenosi treść do KONTRAKT.md.

2026-12-08, ustawienia konta 3–9 — F: done. Kontrakt przeniesiony do sekcji Identity w `KONTRAKT.md`. Frontend i Identity wdrażać razem, ponieważ logowanie może zwrócić krok 2FA lub reaktywacji.

### 2026-12-08: ustawienia konta, paczki 1–2 – `textScale`, `GET Account`, `UpdateProfile`, powrót z łączenia Google (zgodne). F: done (2026-12-08)

- `GET/POST /Identity/Preferences` (`PreferencesDto`, `UpdatePreferences`): nowe pole `textScale` `"sm"|"md"|"lg"|"xl"` (domyślnie `"md"`, migracja `AddTextScale` wpisuje `md` istniejącym kontom). Błąd pola `textScale`: `INVALID_TEXT_SCALE`. Frontend: `data-text-scale` na `<html>`, 90/100/112,5/125 %, klucz `textScale` w localStorage (wiersz w polityce cookies).
- `GET /Identity/Account` → `Identity.Core/DTO/AccountDto.cs`: `{ id, email, name, surname, createdAt, emailConfirmedAt?, google: { linked, email? } }` (`google.email` na razie zawsze `null`, wypełni paczka 7).
- `POST /Identity/UpdateProfile { name, surname }` → `IdentityDto` (jak po zalogowaniu; frontend podmienia nim cache sesji). Błędy pól: `NotEmpty`, `MaximumLength` (50), `INVALID_CHARACTERS` (znaki sterujące). `INVALID_CHARACTERS` dotyczy też `SignUp` (`name`, `surname`).
- Łączenie Google wraca teraz na `/app/settings/security?google=linked|failed` (wcześniej `/app/preferences?google=…`); karta Google przeniesiona z Preferencji do Ustawienia → Bezpieczeństwo.

### 2026-12-07: audyt bezpieczeństwa – limity w Gateway, górne limity pól, ciasteczko Google (zgodne). F: done (2026-12-07)

Raport: `docs/AUDYT-BEZPIECZENSTWA.md`.

- **429 z Gateway:** `{ code: "TOO_MANY_ATTEMPTS", reason }` + `Retry-After` (s), **bez** `retryAfterSeconds` w body (to pole ma tylko 429 z Identity przy blokadzie konta). Ogólnie 1200 żądań/min/IP (zryw 300); `POST /Identity/SignIn` 20/min/IP, `SignUp`, `ForgotPassword`, `ResendConfirmationEmail` 5/min/IP, `ResetPassword`, `ConfirmEmail`, `Unsubscribe` 10/min/IP. Frontend czyta nagłówek `Retry-After` (`api-error.ts`, `cooldown.ts`), więc odliczanie działa bez zmian (sprawdzone w kodzie, F: done).
- **Walidacja:** `SignUp`/`ResetPassword` hasło ≤ 128 (`MaximumLength`), `SignIn` e-mail ≤ 254, hasło ≤ 1024. Frontend: limity i klucze `auth.errors.emailTooLong`, `passwordTooLong` (F: done 2026-12-07).
- **Ciasteczko** `__Host-myapp-google` → `__Host-frtech-google` (tabela cookies w `legal-content.ts` poprawiona, F: done).
- `*/internal/*` przez Gateway → 404 (frontend nie używa). Swagger tylko w `Development`.
- PhotoDrop `POST /PhotoDrop/e/{code}/pin`: 429 także po 30 złych próbach z jednego IP w wydarzeniu (format bez zmian). Nazwa folderu Dysku sprawdzana we frontendzie (`photoDrop.errors.INVALID_FOLDER_NAME`, F: done).

## Decyzje (wspólne, wygrywają z SPEC i BACKEND-FR-TECH)

- 2026-12-08 Kontrakty API: typy i schematy Zod odpowiedzi frontend **generuje** z OpenAPI backendu (`npm run api:spec && npm run api:generate` w `frontend/`, biblioteka `@myapp/shared/util-api-contracts`), nie pisze ich ręcznie. Backend przy zmianie endpointu lub DTO regeneruje je w tej samej zmianie. W odpowiedzi każde pole jest wymagane, a `?` w C# oznacza `| null`. W ciele żądania pole z `?` jest opcjonalne. Stały zbiór wartości stringa: `[property: AllowedValues(...)]` w rekordzie odpowiedzi daje unię na frontendzie. `/internal/` nie trafia do opisu. Wszystkie biblioteki data-access frontendu korzystają z wygenerowanych kontraktów. Wpis w „Zmiany kontraktu” dalej obowiązuje (kody błędów, zgodność). Szczegóły: `docs/KONTRAKTY-API.md`.
- 2026-12-05 Rejestracja: Imię, **Nazwisko (wymagane)**, E-mail, Hasło (8–128, cyfra), Powtórz hasło (tylko frontend), zgoda `acceptTerms`. Bez nazwy użytkownika.
- 2026-12-05 Formularze pomysłu i kontaktu: odłożone, bez backendu.
- 2026-12-05 Wypisanie z e-maili: `POST /Identity/Unsubscribe { token }` (nie GET: skanery linków odpalają GET).
- 2026-12-06 Zalogowany zawsze trafia z `/`, `/login`, `/register`, `/forgot-password` na `/app/dashboard`; na stronach publicznych zamiast „Zaloguj się”/„Załóż konto” ma „Pulpit”. Górny pasek panelu: „Pulpit”, „O nas”, „Kontakt”, bez przełącznika motywu; logo → `/app/dashboard`.
- 2026-12-06 Każda trasa ma guard (`publicGuard`, `guestGuard`, `authGuard`, `featureGuard(flag)`), wymusza to `app.routes.spec.ts`. Flagi tylko w FeatureFlags, globalne, pobierane przy starcie równolegle z sesją; brak backendu → `dashboard` wł., reszta wył.; flaga, której backend nie wysyła, jest wyłączona.
- 2026-12-06 Zakres aplikacji: w panelu tylko Pulpit, Zbiórka zdjęć i Administracja; dzwonek tylko aktualizacje i komunikaty admina; Mailer tylko przez RabbitMQ (ARCHITEKTURA § 1).
- 2026-12-06 Panel administratora D1–D6: tylko role `User` i `Administrator`; blokada, rola i moduły działają natychmiast we wszystkich serwisach (`UserAccessChanged`); usuwanie miękkie z retencją 30 dni i przywracaniem; maile o blokadzie, odblokowaniu i zmianie roli; eksport CSV; panel = rola Administrator **i** flaga `management`. Admin może ręcznie potwierdzić konto z listy.
- 2026-12-06 Sesja: token dostępu 15 min + refresh token z rotacją; „Zapamiętaj mnie” 30 dni (limit 90), bez niego sesja przeglądarki i 24 h; 5 złych prób w 15 min → 5 min blokady (D-S1–D-S4, ARCHITEKTURA § 3).
- 2026-12-06 PhotoDrop: połączenie z chmurą per wydarzenie, kasowane po zamknięciu + 30 min; obowiązkowy test połączenia; decyzje D1–D8 z wartościami domyślnymi (ARCHITEKTURA § 5).
- 2026-12-07 PhotoDrop tylko Dysk Google (kod Dropboxa i OneDrive usunięty, dawne rekordy jako `unavailable`). Logowanie Google: konto Google może mieć inny e-mail niż konto FR-TECH (łączenie tylko z poziomu zalogowanej sesji), zgoda wymagana przy każdym kliknięciu „Zaloguj się przez Google”.
- 2026-12-08 Ustawienia konta (D-U1–D-U10, `docs/USTAWIENIA-KONTA.md`): zębatka = Preferencje + Ustawienia konta + Wyloguj; `/app/settings/{profile,security,account}`; konto bez hasła (z Google) ustawia hasło linkiem z e-maila; 2FA TOTP z kodami zapasowymi, Google pomija 2FA; sesje z natychmiastowym wylogowaniem (claim `session_id`, odwołanie przez `AccessStamp`); dezaktywacja (logowanie przywraca) i usunięcie po 30 dniach (logowanie przywraca); rozmiar tekstu `textScale` w preferencjach; walidacja identyczna po obu stronach (§ 3a).
- 2026-12-08 Odwołanie sesji (zmiana D-U7): bez osobnego komunikatu `SessionRevoked`. Odwołanie odnawia `AccessStamp` i wysyła istniejący `UserAccessChanged`: wszystkie starsze tokeny przestają działać od razu we wszystkich serwisach, urządzenia, które zostają zalogowane, odnawiają token refresh tokenem (jedno dodatkowe żądanie), to urządzenie dostaje nowy token od razu. Claim w JWT nazywa się `session_id` (`sid` przemapowują biblioteki JWT).
- 2026-12-07 Regulamin i cookies: jedna strona `/terms` (§ 9 = polityka prywatności `#privacy`, § 10 = cookies `#cookies` z tabelą), baner „Akceptuj wszystkie” / „Tylko niezbędne” / „Ustawienia”. Niezbędne: `token`, `refresh_token`, `__Host-frtech-google`, zgoda, motyw, język, PhotoDrop; funkcjonalne (za zgodą): `sidebar.collapsed`, `fr-dashboard:*`, `notifications.read/hidden`. Nowe ciasteczko z backendu = wpis tutaj i wiersz w `legal-content.ts`.

## Uwagi do designu (do poprawienia przez projektanta na kanwie)

Foldery `.fr-tech-design/` i `.fr-tech-backend/` są nadpisywane, więc poprawki w nich znikają. Zbieraj tu, przekaż użytkownikowi, usuń po poprawce na kanwie.

- SPEC § 4.4 / § 4.7.1, wiersz `SignUp`: nadal `username` i stare komunikaty; brak `acceptTerms`. Makieta `Login`: brak pola „Nazwisko”.
- SPEC § 4.7.1: stary format walidacji (ProblemDetails, angielskie teksty); obowiązuje format z KONTRAKT.md.
- BACKEND-FR-TECH § 0 i § 2.1: lokalne poprawki z 2026-12-05 zginą przy nadpisaniu (treść w KONTRAKT.md i „Decyzje”). § 2.2: `ConfirmEmail` nie zwraca `{ email }`; § 2.4 `GET password/reset/validate` nie istnieje.
- SPEC § 4 / makieta `Landing`: brak przekierowania zalogowanego z `/` na `/app/dashboard` i przycisku „Pulpit”. Makiety `Dashboard*`: górny pasek z „Start”, „Oferta” i motywem (nieaktualne). SPEC § 4.8: flagi to `GET /FeatureFlags/GetFeatureFlags`.
- Panel administratora (osobna kanwa): przenieść na kanwę projektanta; bez roli Moderator; brak stanu „Konto zablokowane” na logowaniu (`ACCOUNT_BLOCKED`), pustych stanów na mobile, zakładki „Usunięte” z „Przywróć”, „Eksportuj CSV”, statusów `częściowo`/`nieudane` w „Wysłane”. Mega menu otwiera się pod „Pulpit”, nie pod osobnym przyciskiem.
- Strona gościa `/e/:code`: bez dzwonka i navbara aplikacji (wyjątek od SPEC § 4.6, D8); teksty neutralne wobec chmury; plakat QR na tokenach `--print`/`--print-foreground`.
- Pulpit na telefonie: rozmiary 1×1, 2×1, 1×2, 2×2 w menu ⋯, bez osobnego arkusza.
- Dzwonek (`NotifPanel`, `NotifMobile`, BACKEND-FR-TECH § 3): bez wiadomości od użytkowników; zakładka „Od administratora”; „Pokaż starsze” zamiast „Zobacz wszystkie”. Makieta `Main`: bez modułów Projekty, Wiadomości, Kalendarz, Pliki, Ustawienia.
- Logowanie: brak stanu blokady po 5 próbach („Zbyt wiele nieudanych prób logowania. Spróbuj ponownie za m:ss.”) w `Login`/`LoginMobile`; opis „Zapamiętaj mnie” do ustalenia.
- Ustawienia konta (2026-12-08): nowe makiety poza kanwą w `docs/design/ustawienia-konta/index.html` (zębatka z „Ustawienia konta”, Preferencje z kartą „Rozmiar tekstu” i bez karty Google, `/app/settings` z 3 zakładkami, okna, kreator 2FA, drugi krok logowania, ekrany dezaktywacji/usunięcia, `/confirm-email-change`, `/confirm-account-action`); przenieść na kanwę razem z SPEC § 4.9 i nowymi szablonami e-maili (D-U10). Makieta `Main`/SPEC: pozycja „Ustawienia” w sidebarze nadal nie wraca (ustawienia są pod zębatką).
- Szablony e-maili (`.fr-tech-design/emails/notification*`): usunąć blok `{{#if message}}` z kanwy (w Mailerze usunięty).

## Otwarte (czeka na decyzję użytkownika)

- Regulamin `/terms`: dane usługodawcy w `legal-config.ts` to placeholdery; tekst do przejrzenia przez prawnika. Regulamin obiecuje: usuwanie konta na prośbę e-mailem, informację o zmianach 7 dni wcześniej, odpowiedź na reklamację w 14 dni.
- Rejestracja zwraca `EMAIL_TAKEN` (enumeracja kont; dziś ograniczona limitem 5/min/IP). Alternatywa: identyczna odpowiedź i mail „masz już konto”.
- `GET /Identity/password/reset/validate` (sprawdzenie linku i zamaskowany e-mail przed formularzem nowego hasła): robić?
