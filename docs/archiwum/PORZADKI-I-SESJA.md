# Porządki w aplikacji i odświeżanie sesji (refresh token, „Zapamiętaj mnie”)

Stan: **ustalone 2026-12-06, w realizacji** (decyzje użytkownika z tej samej sesji; wszystkie decyzje z § 6 zatwierdzone, robione backend + frontend). Kontrakt obowiązuje dopiero po wpisie backendu w `HANDOFF.md` → „Zmiany kontraktu”. Statusy: `HANDOFF.md`, wiersze „Porządki: …” i „Sesja: …”.

## 0. Co aplikacja robi (po porządkach)

Jedno miejsce, z którego wiadomo, co jest w produkcie, a czego celowo nie ma.

| Obszar | Jest | Czego nie ma (decyzja 2026-12-06) |
|---|---|---|
| Panel `/app` | **Pulpit** (kafelki), **Zbiórka zdjęć** (PhotoDrop, jedyny moduł, `docs/specs/PULPIT-ZBIORKA-ZDJEC.md`), **Administracja** (tylko Administrator), Preferencje pod zębatką | modułów Projekty, Wiadomości, Kalendarz, Pliki, Ustawienia |
| Dzwonek (Notification) | **aktualizacje** aplikacji i **komunikaty od administratora** (publiczne i do wybranych osób), na żywo przez SignalR, maile o powiadomieniach | wiadomości użytkownik → użytkownik, wątków, wyszukiwania odbiorcy |
| Mailer | wysyłka maili **wyłącznie przez RabbitMQ** (konsumenci MassTransit) | API HTTP, trasy w Gateway |
| Sesja | krótki token dostępu + długi **refresh token**, „Zapamiętaj mnie” | – |
| Feature flagi | `dashboard`, `management` (+ `photoDrop` z PhotoDrop B1) | `finance`, `marketplace` (nieużywane) |
| Formularze bez konta | „Wyślij pomysł”, kontakt `/cv` pokazują tylko komunikat | **odłożone**, czekają na decyzję (przypominać po zadaniach) |

Nowe funkcje dopisujemy do tej tabeli i do rejestru modułów (§ 3), a nie jako puste szablony.

---

## 1. Mailer bez API HTTP (backend)

Sprawdzone 2026-12-06: żaden serwis ani frontend nie wywołuje `MailerController` (`RoutesConfiguration.MailerRoutes` nie jest czytane w kodzie C#). Identity i Notification wysyłają maile przez RabbitMQ. Mailer.Api zostaje jako host konsumentów MassTransit.

| Ticket | Co | Gdzie |
|---|---|---|
| M1 | Usunąć `MailerController`. Handlery `ICommandHandler<ConfirmationEmail \| ResetPasswordEmail \| NotificationEmail>` zostają, jeśli wołają je konsumenci; inaczej logika idzie do konsumentów, a handlery znikają. Sprawdzić, czy Mailer.Api potrzebuje jeszcze polityki Internal i Swaggera (zostaje health check). | `Mailer.Api/Controllers`, `Mailer.Api/Program.cs` |
| M2 | Usunąć `MailerRoutes` z `RoutesConfiguration` i klucz `MailerRoutes` z `sharedSettings*.json` oraz `deploy/{local,production}/config/shared/sharedSettings.json`. | `Shared.Core/Configuration/RoutesConfiguration.cs` |
| M3 | Gateway: usunąć trasę i klaster `Mailer` (`Mailer/{**catch-all}`) z `appsettings*.json` i `deploy/*/config/gateway`. | `Gateway.Api` |
| M4 | Dokumentacja: tabela serwisów w `backend-architecture`, `backend-messaging`, `deploy/README.md`, PODSUMOWANIE § 2. | skille, notatki |

Sekrety: `SHARED_SETTINGS` bez `MailerRoutes`, `GATEWAY_SETTINGS` bez trasy `Mailer`. Zgodność: nic nie korzystało, więc bez wpływu na frontend.

---

## 2. Dzwonek tylko z aktualizacjami i komunikatami admina (backend + frontend)

Typy powiadomień po zmianie: `update` (aktualizacja, zawsze publiczna) i `admin` (od administratora: ogłoszenie publiczne albo wiadomość do wybranych). Typ `user` znika.

### Backend (Notification, Mailer)

| Ticket | Co |
|---|---|
| N1 | Usunąć `POST /Notification/messages`: `SendMessage` (komenda, handler), `SendMessageRequest` + walidator, `CannotMessageYourselfException`, `TooManyMessagesException` (jeśli nic innego go nie używa), limit 20/h i jego indeks, klucze `.resx` (`CannotMessageYourself`, `Email_Reply`, teksty limitu) z ręcznym `.Designer.cs`. |
| N2 | Domena: `NotificationItem.CreateMessage`, `NotificationType.User`, kolumny `SenderId`, `SenderName`, `SenderInitials` (używane tylko przez typ `user`; autor wysyłki admina jest w `NotificationBatch`). `NotificationSenderDto` i pole `sender` w `NotificationDto` usunięte. |
| N3 | Migracja `RemoveUserMessages`: kasuje powiadomienia typu `User` (z ich stanami per użytkownik), usuwa kolumny nadawcy i indeks limitu. `Down` przywraca puste kolumny (danych nie odtwarza: zapisać to w migracji). Sprawdzić `Up`/`Down` na bazie z wierszami (`backend-data`). |
| N4 | Filtr `messages` zostaje jako klucz kontraktu (zgodność), znaczy teraz „tylko `admin`”. Komentarze w `NotificationFilter` i Swaggerze. |
| N5 | Mailer + `Mailer.Contracts`: z `NotificationEmail` usunąć `SenderName`, `SenderInitials`; z szablonów `notification.*` (PL i `en/`) gałąź „X wysłał(a) Ci wiadomość” i przycisk „Odpowiedz”. Zmiana kontraktu RabbitMQ: wdrażać Notification i Mailer razem, przy pustej kolejce. |
| N6 | `IdentityRoutes.GetUser` i `IUserDirectory.FindAsync`: zostają, jeśli używa ich wysyłka admina lub maile (sprawdzić); inaczej usunąć razem z kluczem w `SHARED_SETTINGS`. |
| N7 | Testy jednostkowe Notification bez przypadków wiadomości; live: admin → `direct/batch` i `announcements` dalej działają, dzwonek i mail. |

### Frontend

| Ticket | Co |
|---|---|
| NF1 | Typ `NotificationType` = `'update' \| 'admin'`, bez `sender` (avatar z inicjałami nadawcy, „Odpowiedz”). Zakładka `messages` z etykietą **„Od administratora” / „From admin”** (D-N1). |
| NF2 | „Zobacz wszystkie” w dzwonku prowadzi dziś do `/app/messages`, które znika (§ 3). Zamiast tego: **doładowywanie kolejnych stron w samym panelu** (`nextCursor`), bez osobnej strony (D-N2). |
| NF3 | e2e i mocki (`identity-mock.ts`, specy dzwonka) bez typu `user`. |

Design: makiety `NotifPanel`, `NotifMobile` i BACKEND-FR-TECH § 3 pokazują wiadomości od użytkowników: wpis w HANDOFF „Uwagi do designu”.

---

## 3. Panel tylko z tym, co istnieje (frontend)

To jest ticket **F0** z `PULPIT-ZBIORKA-ZDJEC.md` § 1 (rejestr modułów `APP_MODULES`). Uzupełnienia z decyzji 2026-12-06:

- Usuwane moduły: **Projekty, Wiadomości, Kalendarz, Pliki, Ustawienia** (z `APP_MODULES`, `ModuleSlug`, i18n `dashboard.modules.*`, `dashboard.page.*`, `titles.*`, trasy `:module`, `ModulePage`, testów, mega menu).
- Jedyny moduł: **Zbiórka zdjęć** (`photo-drop`, flaga `photoDrop`); do czasu PhotoDrop F1 sekcja „Moduły” w sidebarze jest pusta albo ukryta.
- Komponent `calendar` w `libs/shared/ui` zostaje (biblioteka UI, używa go `date-picker`); znika tylko moduł.
- Flagi `finance` i `marketplace`: usunąć z `FeatureFlagsConfiguration` (FeatureFlags.Core), `appsettings*.json`, `deploy/*/config/featureflags`, modelu frontendu (`feature-flags.models.ts`), specy i mocków e2e. Sekret `FEATUREFLAGS_SETTINGS` bez nich.

---

## 4. Refresh token, „Zapamiętaj mnie” i limit prób logowania (backend Identity + frontend)

### 4.1 Model

- **Token dostępu** (JWT, ciasteczko `token`, jak dziś): krótki, domyślnie **15 min** (`ExternalAuthorizationConfiguration.Expiry`). Ciasteczko wygasa razem z JWT.
- **Refresh token**: losowe 32 bajty (base64url), w bazie **tylko skrót SHA-256**. Ciasteczko `refresh_token`: `HttpOnly`, `Secure`, `SameSite` jak `token`, `Path=/Identity` (nie leci do innych serwisów).
- **Bez „Zapamiętaj mnie”**: ciasteczko sesyjne (bez `Expires`, znika po zamknięciu przeglądarki), ważność po stronie serwera **24 h** od ostatniego odświeżenia.
- **Z „Zapamiętaj mnie”**: ciasteczko trwałe, **30 dni** od ostatniego odświeżenia (przesuwane przy każdej rotacji), **twardy limit 90 dni** od zalogowania (potem logowanie hasłem).
- **Rotacja przy każdym odświeżeniu**: stary token oznaczony jako zastąpiony, nowy w tej samej rodzinie (`FamilyId` = jedno logowanie na jednym urządzeniu).
- **Wykrycie kradzieży**: użycie już zastąpionego tokenu po okresie łaski → unieważnienie całej rodziny, 401.
- **Okres łaski 30 s** (wyścig kart/żądań): zastąpiony token użyty w ciągu 30 s od rotacji dostaje nowy token dostępu bez nowego refresh tokenu (przeglądarka ma już nowszy, ciasteczka są wspólne dla kart).
- Przy każdym odświeżeniu stan konta z bazy: usunięte → 401 i czyszczenie ciasteczek, zablokowane → 403 `ACCOUNT_BLOCKED`, rola/moduły zawsze aktualne (nowy `AccessStamp`).

### 4.2 Kontrakt

| Endpoint | Zmiana |
|---|---|
| `POST /Identity/SignIn` | nowe pole `rememberMe: bool` (domyślnie `false`, zgodne wstecz). Ustawia `token` i `refresh_token`. |
| `POST /Identity/Refresh` (nowy) | bez body, anonimowy, czyta `refresh_token`. 200 `IdentityDto` + nowe ciasteczka; 401 `SESSION_EXPIRED` (brak, wygasły, unieważniony, ponowne użycie) + czyszczenie obu ciasteczek; 403 `ACCOUNT_BLOCKED`. `Cache-Control: no-store`. |
| `GET /Identity/IsAuthorized` | gdy token dostępu wygasł, a `refresh_token` jest ważny → odświeża po cichu (jak `Refresh`) i zwraca użytkownika. Start aplikacji bez zmian po stronie frontendu. |
| `GET /Identity/Logout` | anonimowy (działa też z wygasłym tokenem dostępu): unieważnia rodzinę z ciasteczka, czyści oba ciasteczka. |
| Reset hasła, blokada, usunięcie konta | unieważniają **wszystkie** refresh tokeny użytkownika (zamyka też otwarte zadanie „unieważnianie sesji po resecie hasła”). |

### 4.3 Backend: tickety

| Ticket | Co |
|---|---|
| S1 | Encja `RefreshToken` (Id, UserId, FamilyId, TokenHash unikalny, RememberMe, CreatedAt, ExpiresAt, FamilyExpiresAt, ReplacedAt, ReplacedById, RevokedAt, RevokedReason), konfiguracja EF, repozytorium (`ExecuteUpdate` przy unieważnianiu rodziny / użytkownika), migracja `AddRefreshTokens`. |
| S2 | `IRefreshTokenService` (Application) + implementacja (Infrastructure): wydanie, rotacja z blokadą wiersza (`SELECT … FOR UPDATE` albo warunek w `ExecuteUpdate`), łaska, wykrycie ponownego użycia. `TimeProvider` w testach. |
| S3 | `HttpContextTokenService`: drugie ciasteczko, `Expires` ciasteczka `token` = wygaśnięcie JWT, sesyjne vs trwałe `refresh_token`. |
| S4 | `SignIn` (+`RememberMe`), `Refresh` (nowa komenda/handler), `IsAuthorized` (cicha odnowa), `Logout` (anonimowy, unieważnienie). Kody `SESSION_EXPIRED` PL/EN w `.resx`. |
| S5 | Unieważnianie przy resecie hasła, blokadzie, usunięciu (miękkim i trwałym). |
| S6 | Sprzątanie: istniejący job czyszczący Identity kasuje tokeny wygasłe/unieważnione starsze niż 7 dni. |
| S7 | Konfiguracja `RefreshTokenConfiguration` w `appsettings.json` Identity: `Lifetime` 1 d, `RememberMeLifetime` 30 d, `AbsoluteLifetime` 90 d, `ReuseGracePeriod` 30 s, `CookieName`. `Expiry` tokenu dostępu 15 min. Sekret `IDENTITY_SETTINGS` + `deploy/*/config/identity`. |
| S8 | Testy jednostkowe (rotacja, łaska, ponowne użycie → rodzina, wygaśnięcie 24 h / 30 d / 90 d, zablokowany, usunięty, wylogowanie, reset) i live w Dockerze przez Gateway (ciasteczka, `Path=/Identity`). |
| S9 | `AccessStampRegistry` / `AccessStampSeeder` w Shared liczą czas życia z `Expiry`: sprawdzić, że skrócenie do 15 min niczego nie psuje. |

### 4.4 Frontend: tickety

| Ticket | Co |
|---|---|
| SF1 | Checkbox „Zapamiętaj mnie” → `rememberMe` w `SignIn` (`login-form`, `auth-api`, schema). |
| SF2 | `session-renewal.interceptor`: po 401 woła **`POST /Identity/Refresh`** (jedno żądanie dla równoległych, `Refresh` dopisany do `SESSION_REQUESTS`), potem powtarza żądanie; 401 z `Refresh` → stan wylogowania i `/login`. Odnowa po zmianie roli dalej działa (Refresh wydaje token z aktualnym `AccessStamp`). |
| SF3 | Odnowa z wyprzedzeniem (opcjonalnie): timer ~1 min przed wygaśnięciem tokenu dostępu, tylko w aktywnej karcie, synchronizacja kart przez `BroadcastChannel`/Web Locks. |
| SF4 | SignalR: po udanym `Refresh` ponowne połączenie z hubem (hub nie zamyka połączenia po wygaśnięciu JWT, otwarte zadanie Notification). |
| SF5 | e2e: mock `Refresh` w `identity-mock.ts`, scenariusze: wygasły token → odnowa → powtórzone żądanie; nieudana odnowa → `/login`; checkbox wysyła `rememberMe`. Capacitor: `CapacitorCookies` obsługuje oba ciasteczka (sprawdzić na urządzeniu). |

### 4.5 Kolejność wdrożenia

Backend S1–S9 i frontend SF1–SF5 wchodzą razem (D-S4), więc `Expiry` = 15 min od razu. Stary frontend z nowym backendem dostawałby 401 co 15 min (brak SF2): wdrażać razem.

---

### 4.6 Limit prób logowania (D-S3)

- Licznik per **znormalizowany e-mail**, także dla e-maili bez konta (inaczej blokada zdradzałaby, że konto istnieje). Tabela `SignInAttempts` w Identity (`Key` = e-mail, `FailedCount`, `WindowStartedAt`, `LockedUntil`): działa przy wielu instancjach.
- Nieudana próba (złe hasło lub brak konta) zwiększa licznik; licznik starszy niż 15 min liczy się od nowa. Piąta nieudana próba ustawia `LockedUntil = teraz + 5 min`.
- W czasie blokady każda próba, także z dobrym hasłem, dostaje **429 `TOO_MANY_ATTEMPTS`** z nagłówkiem `Retry-After` (sekundy) i komunikatem PL/EN z liczbą minut; hasło nie jest wtedy sprawdzane.
- Udane logowanie zeruje licznik. Konto niepotwierdzone / zablokowane przez admina nie jest „nieudaną próbą” (hasło było dobre).
- Konfiguracja `SignInThrottlingConfiguration` w Identity: `MaxFailedAttempts` 5, `FailureWindow` 00:15:00, `LockoutDuration` 00:05:00.
- Świadomy kompromis: ktoś znający e-mail może co 5 min blokować logowanie na to konto (reset hasła i odnowa sesji refresh tokenem działają dalej). Limit per IP – osobno, jeśli zajdzie potrzeba.
- Frontend: przy 429 komunikat pod formularzem logowania z `reason` (zawiera czas), przycisk „Zaloguj” zablokowany do końca `Retry-After`.

## 5. Kolejność całości

1. M1–M4 (Mailer) – małe, niezależne.
2. N1–N7 + NF1–NF3 (dzwonek) – razem, bo zmienia się kontrakt.
3. F0 z PULPIT-ZBIORKA-ZDJEC (sidebar) + flagi `finance`/`marketplace`.
4. S1–S9, potem SF1–SF5 (sesja).
5. Dalej PULPIT-ZBIORKA-ZDJEC.

## 6. Decyzje (ustalone 2026-12-06)

| Id | Pytanie | Ustalenie |
|---|---|---|
| D-N1 | Etykieta zakładki dzwonka po usunięciu wiadomości | „Od administratora” / „From admin” (klucz `messages` bez zmian) |
| D-N2 | „Zobacz wszystkie” w dzwonku | doładowywanie w panelu, bez osobnej strony |
| D-N3 | Istniejące wiadomości typu `user` w bazie | kasowane migracją |
| D-S1 | Czasy życia | dostęp 15 min, refresh 24 h (sesja przeglądarki) / 30 dni z „Zapamiętaj mnie”, twardy limit 90 dni |
| D-S2 | Lista aktywnych sesji („Wyloguj z innych urządzeń”) | nie teraz (model `FamilyId` na to pozwala) |
| D-S3 | Limit prób logowania | **5 nieudanych prób w ciągu 15 min → logowanie na to konto zablokowane na 5 min** (§ 4.6) |
| D-S4 | Skrócenie tokenu dostępu do 15 min | od razu, bo backend i frontend wchodzą razem |

## 7. Odłożone (przypominać po zakończeniu zadań)

- **„Wyślij pomysł”** (strona startowa) i **formularz kontaktu w `/cv`**: dziś tylko komunikat, bez backendu. Decyzja użytkownika z 2026-12-05: nie robić, mogą się zmienić. Czeka na nową decyzję: co ma się dziać z wysłaną treścią (mail do właściciela przez Mailer? zapis w bazie? panel admina?), antyspam, zgoda RODO.
