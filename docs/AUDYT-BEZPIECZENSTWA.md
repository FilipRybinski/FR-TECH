# Audyt bezpieczeństwa i jakości FR-TECH (repo MyApp)

Ostatni pełny audyt: **2026-12-07**. Zakres: cały backend (`microservices/`), frontend (`frontend/`), konfiguracja nginx/Gateway, lokalny stos. Metoda: przegląd kodu (zapytania SQL, autoryzacja per endpoint, walidacja wejścia, renderowanie HTML, pliki, przekierowania, OAuth, tokeny), testy jednostkowe dla każdej poprawki, sprawdzenie na żywo na `deploy/local`. Jak działa system: [ARCHITEKTURA.md](ARCHITEKTURA.md).

Legenda: ✅ naprawione w tym audycie · 🟢 sprawdzone, bez zastrzeżeń · 🟡 ryzyko zaakceptowane / do decyzji · 🔧 rekomendacja (większa zmiana, nie zrobiona).

## 1. Wynik w skrócie

| Obszar | Stan |
|---|---|
| SQL injection | 🟢 brak: EF Core LINQ, surowy SQL tylko `FormattableString`/parametry, `ILIKE` z escapowaniem `%`/`_`/`\` |
| Autoryzacja i IDOR | 🟢 każde zapytanie właściciela filtrowane po `OwnerUserId` z JWT (obce id → 404); admin: nie może modyfikować siebie ani ostatniego admina |
| Tokeny wewnętrzne | ✅ sesyjny JWT nie mógł udawać wewnętrznego przy wspólnym kluczu w dev → claim `token_use=internal`, różne klucze, blokada `/internal/` w Gateway |
| CORS | ✅ dopasowanie prefiksem (`https://localhost.evil.com` przechodził z credentials) → dokładne originy |
| Limity / DoS | ✅ brak limitów na wejściu → rate limiter w Gateway; ✅ PIN zbiórki: limit per IP oprócz per urządzenie |
| XSS | ✅ okładka i miniatury PhotoDrop z typem od organizatora (np. `text/html`, `image/svg+xml`) → biała lista typów; ✅ nazwy użytkowników w `[innerHTML]` dialogu admina → escapowanie |
| Walidacja | ✅ brak górnych limitów hasła/e-maila (PBKDF2 na megabajtowym haśle) → 128/254, logowanie 1024; ✅ nazwa folderu na Dysku sprawdzana we frontendzie |
| Wstrzyknięcie w zapytanie Drive | ✅ `'` i `\` w nazwie/id nie były escapowane w `q=` → `QueryValue` |
| Swagger | ✅ wystawiony w produkcji → tylko `Development` |
| Nagłówki | ✅ `Content-Security-Policy: frame-ancestors 'none'; object-src 'none'; base-uri 'self'` obok `X-Frame-Options` |

## 2. Backend: ustalenia i poprawki

### 2.1 Token wewnętrzny vs sesyjny ✅
- **Problem:** polityka `Internal` sprawdzała tylko podpis kluczem wewnętrznym. W `sharedSettings.Development.json` i `deploy/local` klucz wewnętrzny był **identyczny** z zewnętrznym, więc ciasteczko `token` zalogowanego użytkownika otwierało endpointy `internal/` (lista użytkowników, linki wypisania). Produkcja miała różne klucze, ale nic tego nie wymuszało.
- **Poprawka:** `InternalTokenFactory` dodaje claim `token_use=internal`; polityka `Internal` go wymaga, a domyślna polityka odrzuca tożsamość typu Internal bez claimu. Nowe, losowe klucze wewnętrzne w dev i `deploy/local`. Gateway zwraca 404 dla każdej ścieżki z segmentem `internal` (bez względu na wielkość liter i kodowanie).
- **Sprawdzone na żywo:** sesyjny JWT jako `Bearer` prosto na `identity:8080/Identity/internal/...` → 401; `/Identity/internal/...` i `/Identity/Internal/...` przez :8080 → 404; rejestracja → mail → potwierdzenie (Identity → ActionTokens z nowym claimem) działa.
- **Wdrożenie:** wszystkie serwisy naraz (stary serwis nie wyśle claimu, nowy go zażąda).

### 2.2 CORS w Gateway ✅
`SetIsOriginAllowed(o => urls.Any(o.StartsWith))` przepuszczał `https://localhost.evil.com` (produkcja ma `https://localhost` dla Capacitora) razem z `AllowCredentials`. Teraz dokładne porównanie (bez wielkości liter i końcowego `/`). Na żywo: `http://localhost:8080` → ACAO, `https://localhost.evil.example` → brak.

### 2.3 Rate limiter w Gateway ✅ (nowe)
- **Dlaczego:** limity były tylko punktowe (logowanie per konto, PhotoDrop per IP, cooldown maili). Jeden klient mógł zalać dowolny endpoint, a ForgotPassword/SignUp dało się używać do zasypywania skrzynek i enumeracji.
- **Jak:** `Microsoft.AspNetCore.RateLimiting`, limitery łańcuchowe (`Gateway.Api/Security/Extensions.cs`):
  - ogólny token bucket per IP: 1200 żądań/min, zryw 300 (WebSockety huba pominięte);
  - okno stałe per IP dla `POST` kont: `SignIn` 20/min, `SignUp`, `ForgotPassword`, `ResendConfirmationEmail` 5/min, `ResetPassword`, `ConfirmEmail`, `Unsubscribe` 10/min;
  - odpowiedź 429 `{ code: "TOO_MANY_ATTEMPTS", reason }` (PL/EN) z `Retry-After`, ten sam format co reszta API.
- **Adres klienta:** `ForwardedHeaders` (XFF, Proto, limit 2) ufa tylko sieciom prywatnym (10/8, 172.16/12, 192.168/16, loopback, fc00::/7). IPv6 grupowane po /64. Przy okazji naprawione: YARP przekazywał do serwisów IP kontenera nginx, więc limity PhotoDrop per IP liczyły wszystkich gości razem.
- **Konfiguracja:** opcjonalna sekcja `RateLimitingConfiguration` w Gateway (`Enabled`, `RequestsPerIpPerMinute`, `BurstPerIp`, `AccountPerIpPerMinute`); bez niej działają wartości domyślne z kodu.
- **Na żywo:** 7 × `ForgotPassword` → `204 ×5, 429 ×2`, `Retry-After: 60`.
- 🟡 Liczniki w pamięci instancji Gateway (przy kilku replikach limit mnoży się przez ich liczbę; ewentualnie Redis). Jeśli przed nginx stanie publiczne proxy spoza sieci prywatnych, dopisać je do zaufanych, inaczej wszyscy dostaną jego IP.

### 2.4 PhotoDrop ✅
- **PIN:** 5 złych prób na *urządzenie*, ale `deviceId` wybiera klient, więc nowy GUID = nowe 5 prób (PIN 4 cyfry = 10 000 kombinacji). Dodany limit 30 złych prób na IP w wydarzeniu (`limits.PinAttemptsPerIp`), blokada 15 min, `attemptsLeft` = minimum z obu. Test: nowe `deviceId` z jednego IP nie omijają limitu.
- **Typ obrazu:** okładka i miniatury szły z `Content-Type` zapisanym w Dysku (kontroluje go organizator) → możliwy HTML/SVG z naszego originu. Teraz biała lista (`jpeg`, `png`, `webp`, `gif`, `heic`, `heif`, `avif`), reszta `application/octet-stream`.
- **Zapytanie Drive:** `name = '{marker}'` i `'{folderId}' in parents` bez escapowania. Teraz `\` i `'` escapowane (`GoogleDriveProvider.QueryValue`).

### 2.5 Identity ✅
- Hasło bez górnej granicy (PBKDF2 na kilku MB = tani DoS): nowe hasło 8–128, logowanie ≤ 1024, e-mail ≤ 254. Te same limity we frontendzie.
- Ciasteczko przepływu Google `__Host-myapp-google` → `__Host-frtech-google`, nazwa aplikacji Data Protection `FrTech.Identity` (unieważnia tylko trwające w chwili wdrożenia logowania Google).

### 2.6 Notification ✅
`CtaUrl`: na Linuksie `Uri.TryCreate("/app/x", Absolute)` daje `file:///app/x`, więc link w mailu mógł być `file://`. Teraz jako absolutny przechodzi tylko `https`, ścieżki budowane od adresu aplikacji.

### 2.7 Sprawdzone bez zastrzeżeń 🟢
Eksport CSV neutralizuje formuły (`=`, `+`, `-`, `@`); maile: wartości w Handlebars escapowane; OAuth: `state` + PKCE, jednorazowy, `returnTo` z białej listy; kody i tokeny z `RandomNumberGenerator`; refresh tokeny i tokeny akcji tylko jako SHA-256; hub SignalR sprawdza ciasteczko i stempel dostępu; reset hasła unieważnia sesje; `Logout` to `POST`; ciasteczka `HttpOnly`/`Secure`/`SameSite=Lax`; nginx loguje bez URI i query.

### 2.8 Zaakceptowane / do decyzji 🟡
- `SignUp` zwraca `EMAIL_TAKEN` (enumeracja kont). Ograniczone limitem 5/min/IP; pełne rozwiązanie = ta sama odpowiedź i mail „masz już konto” (zmiana UX, decyzja użytkownika).
- Treść zdjęć gości nie jest skanowana (wariant A, plik idzie prosto do Dysku); sprawdzana jest sygnatura po wysłaniu.
- `FakeStorage` (tylko `Development`) nie sanityzuje `sessionId` w ścieżce pliku; poza `Development` serwis z `useFake` nie startuje.
- Pełna polityka CSP dla aplikacji (skrypty, style) nie jest ustawiona; jest tylko `frame-ancestors`/`object-src`/`base-uri`. Pełna wymaga sprawdzenia Angulara (style inline), GSAP i Google.

## 3. Frontend: ustalenia i poprawki

- ✅ **XSS w dialogu admina:** `AdminConfirm` przekazywał opis z imieniem i e-mailem użytkownika do `zDescription`, renderowanego przez `[innerHTML]`. Sanitizer Angulara wycina skrypty, ale przepuszcza `<img>`, linki i style (phishing w panelu admina). Teraz `escapeHtml` + test.
- ✅ **Walidacja formularzy** zgodna z backendem: e-mail ≤ 254, hasło 8–128 z cyfrą (rejestracja, reset), nazwa folderu Dysku 1–80 bez `/ \ : * ? " < > |` (nowe komunikaty PL/EN).
- 🟢 Pozostałe: `bypassSecurityTrust*` tylko dla SVG wykresu z generatora; schematy Zod na każdej odpowiedzi API; URL sesji wysyłania tylko w pamięci, `credentials: omit`; guardy na każdej trasie (nawigacja), uprawnienia egzekwuje backend; żadnych tokenów w `localStorage`.
- ✅ nginx: CSP `frame-ancestors`, format logu `frtech_safe`, usunięta trasa `/Mailer` (Mailer nie ma API).

## 4. Rekomendacje architektoniczne 🔧

Nie robione w tym audycie (większe zmiany, warto zaplanować):

1. **Walidacja konfiguracji przy starcie.** `GetOptions` wiąże sekcje bez sprawdzania. `ValidateDataAnnotations().ValidateOnStart()` + reguła „klucz wewnętrzny ≠ zewnętrzny, ≥ 32 bajty”. Brak sekcji kończyłby się błędem startu zamiast `null` w trakcie działania.
2. **Health checks** (`/health/ready` z Postgres, RabbitMQ, Redis) w każdym serwisie i `healthcheck` w compose; dziś zdrowie = „kontener żyje”.
3. **Komendy zamiast zapytań dla zmian.** Kilka mutacji (np. `SaveDashboardLayout`) idzie przez `IQueryHandler`, bo zwraca wynik. Lepiej `ICommandHandler<TCommand, TResult>`: czytelny podział CQRS i możliwość wspólnej transakcji/outboxu dla komend.
4. **PhotoDrop: podział plików przypadków użycia.** `UseCases/Events.cs` (~550 linii) i `Guest.cs` (~570) zawierają po kilkanaście handlerów; reszta serwisów ma plik na przypadek użycia i wstrzykiwanie w konstruktorze kontrolera zamiast `[FromServices]` per akcja.
5. **Walidatory bez I/O synchronicznego.** `SignUpValidator` pyta bazę synchronicznie; unikalność e-maila sprawdzać w handlerze (i tak chroni ją indeks unikalny) albo `MustAsync`.
6. **Rate limiter rozproszony** (Redis) przy więcej niż jednej instancji Gateway.
7. **Usunąć martwy projekt TrashTracker** z `microservices/` (nie ma trasy, nie jest wdrażany).
8. **Enumeracja kont przy rejestracji** (§ 2.8).
9. **Pełne CSP** (§ 2.8) i raport naruszeń.

## 5. Wcześniejszy przegląd (przed 2026-12-07)

| Ustalenie | Zmiana | Do sprawdzenia na produkcji |
| --- | --- | --- |
| Sekrety mogły trafiać do warstw obrazów i cache CI | publikacja z ustawieniami z repo, `deploy/` poza kontekstem Dockera, tag SHA | obrócić wartości z dawnych buildów |
| Logi nginx z URI i parametrami (callbacki, linki) | format bez URI, argumentów i nagłówków | to samo w zewnętrznym proxy/CDN |
| Ciasteczka cross-site, wylogowanie `GET` | `SameSite=Lax`, `POST`, bootstrap admina tylko dla potwierdzonego adresu | kanoniczny origin, pusty `CookieSettingsConfiguration.Domain`, Capacitor osobno |
| AutoMapper z podatnościami | usunięty | audyt zależności po aktualizacjach |
| SMTP oportunistyczny | SSL/TLS na 465, STARTTLS na pozostałych | test z prawdziwym serwerem |
| Wspólny użytkownik PostgreSQL | instrukcja ról per baza, bindy na loopback | role, brak dostępu między bazami, próba odtworzenia kopii |

## 6. Weryfikacja

- `dotnet build` + `dotnet test`: 333/333 (nowy projekt `MyApp.Gateway.Tests.Unit`, nowe testy PIN, zapytania Drive, linków maili, limitów hasła).
- `npm run check` we frontendzie: format, lint, testy, build, typecheck, dependency-cruiser, Knip – exit 0.
- `deploy/local` przebudowany (wszystkie obrazy, w tym testy i e2e w obrazie `web`), zdrowie OK, Google `Available` = `true`, testy na żywo z § 2.1–2.3, brak `fail`/`crit` w logach.
- Do sprawdzenia we właściwym środowisku: prawdziwy OAuth, SMTP, role PostgreSQL, proxy przed nginx (XFF), kopie zapasowe.
