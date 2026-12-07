# Google: logowanie i Dysk (Zbiórka zdjęć), lokalnie i na produkcji

PhotoDrop to moduł **Zbiórka zdjęć**. Organizator łączy własny Dysk Google przez OAuth, a goście otwierają link `/e/{code}` i wysyłają zdjęcia prosto do jego folderu. Logowanie przez Google (Identity) to **osobna zgoda i osobny klient OAuth**. Obsługiwany jest tylko Dysk Google (kod Dropboxa i OneDrive usunięto 2026-12-07).

Jak działa całość (architektura, bezpieczeństwo): [ARCHITEKTURA.md](ARCHITEKTURA.md). Wdrożenie całego stosu: [WDROZENIE-PRODUKCJA.md](WDROZENIE-PRODUKCJA.md). Uruchomienie lokalne: [URUCHOMIENIE-LOKALNE.md](../URUCHOMIENIE-LOKALNE.md).

## 1. Jak to działa

- Organizator w kreatorze (krok 2) loguje się do Google (OAuth 2 + PKCE). PhotoDrop dostaje **refresh token**, szyfruje go AES-256-GCM (`tokenEncryption`) i trzyma w bazie `FrTechPhotoDrop`. Zdjęć nie zapisujemy po naszej stronie.
- Powrót z ekranu zgody: `{publicBaseUrl}/PhotoDrop/connections/google/callback`, potem przekierowanie do `{appOrigin}/app/photo-drop/...`.
- Gość wysyła plik **z przeglądarki prosto do Dysku** (sesja wznawiana, kawałki 8 MiB). Google dostaje `appOrigin` jako origin sesji, żeby przeglądarka mogła robić PUT (CORS).
- Zakresy: `openid`, `email`, `https://www.googleapis.com/auth/drive.file` (tylko pliki i foldery utworzone przez aplikację). Zgoda z szerszym zakresem jest odrzucana (`SCOPE_MISMATCH`) i cofana.
- Redis trzyma stan OAuth, stan wysyłek, cache tokenów dostępu i liczniki limitów. Pusty adres Redis = pamięć jednej instancji.

## 2. Konfiguracja `PhotoDropConfiguration`

Szablon: `microservices/PhotoDrop/PhotoDrop.Api/appsettings.json`; lokalnie `deploy/local/config/photodrop/appsettings.json`; produkcja `deploy/production/config/photodrop/appsettings.json` (montowany w miejsce `appsettings.json`), sekret GitHub `PHOTODROP_SETTINGS`.

| Klucz | Znaczenie | Lokalnie | Produkcja |
|---|---|---|---|
| `publicBaseUrl` | publiczny adres: linki gości `/e/{code}` i callback OAuth | `http://localhost:4200` (Nx) / `:8080` (Docker) | `https://fr-tech.pl` |
| `appOrigin` | origin frontendu (powrót po zgodzie, CORS sesji Google) | jak wyżej | `https://fr-tech.pl` |
| `providers.google.enabled` | Dysk widoczny w kreatorze | `true` | `true` po teście |
| `providers.google.useFake` | fałszywa chmura. **Tylko `Development`**, inaczej serwis nie wystartuje | `true` (Nx) / `false` (Docker, prawdziwy Dysk) | `false` |
| `providers.google.clientId` / `clientSecret` | klient OAuth „Drive” | z konsoli | z konsoli |
| `tokenEncryption.currentKeyId` + `keys` | klucze AES refresh tokenów: id → base64 z 32 bajtów | `dev1` | własny, tajny |
| `pinTokenKey` | HMAC tokenów PIN (base64, 32 bajty); puste = wyprowadzony z `tokenEncryption` | puste | ustawić |
| `redisConnectionString` | patrz § 1 | puste | `redis:6379` |
| `limits.*`, `jobs.*` | limity gości (m.in. `PinAttempts` 5/urządzenie, `PinAttemptsPerIp` 30/wydarzenie) i zadania okresowe | domyślne | domyślne |

Klucz 32 bajtów: `openssl rand -base64 32` albo `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`.

**Rotacja klucza AES:** dodaj nowy wpis do `keys`, przestaw `currentKeyId`, starego **nie usuwaj** (nim są zaszyfrowane istniejące tokeny). Zgubiony klucz = organizatorzy łączą Dysk od nowa. Zmiana `pinTokenKey` unieważnia wydane tokeny PIN.

## 3. Lokalnie

**Nx + Rider (wariant A):** profil `http` uruchamia serwisy jako `Development`; `appsettings.Development.json` PhotoDrop ma `useFake: true`. Symulator zgody (`/PhotoDrop/dev/fake-oauth/google/authorize`) pozwala sprawdzić też odmowę i zbyt szeroki zakres; foldery z `[full]`, `[nowrite]`, `[blocked]` w nazwie symulują błędy testu.

**Docker (wariant B, `deploy/local`, http://localhost:8080):** `identity` i `photodrop` działają w `Development` (Google akceptuje `http://localhost` tylko tam), konfiguracja z `deploy/local/config/{identity,photodrop}` przetrwa przebudowę obrazów. Prawdziwy Dysk jest włączony (`useFake: false`).

### Klienci OAuth (Google Cloud, projekt testowy)

1. **APIs & Services → Library:** włącz **Google Drive API**.
2. **Google Auth Platform:** Branding (nazwa, e-maile), Audience **External**, status **Testing**, swoje adresy w **Test users**. Data Access: `openid`, `email`, `profile`, `.../auth/drive.file`.
3. **Clients → Create client → Web application**, po jednym na zastosowanie:

   | Klient | Authorized redirect URI | Gdzie wpisany |
   | --- | --- | --- |
   | Logowanie, Docker | `http://localhost:8080/Identity/Google/Callback` | `deploy/local/config/identity/appsettings.json` → `GoogleLoginConfiguration` |
   | Dysk, Docker | `http://localhost:8080/PhotoDrop/connections/google/callback` | `deploy/local/config/photodrop/appsettings.json` → `providers.google` |
   | Logowanie, Nx (:4200) | `http://localhost:4200/Identity/Google/Callback` | `dotnet user-secrets` projektu `Identity.Api` |

   Dokładnie ta pisownia, bez końcowego ukośnika. W trybie Testing refresh token Dysku może wygasnąć po 7 dniach.

Po zmianie konfiguracji: `docker compose --profile apps up -d --force-recreate identity photodrop` (w `deploy/local`), potem `curl http://localhost:8080/Identity/Google/Available` → `true`.

### Próba od początku do końca

1. Na `/login` zaznacz zgodę, **Zaloguj się przez Google** kontem testowym → pulpit. Wyloguj i zaloguj ponownie tym samym kontem (to samo konto FR-TECH).
2. Konto hasłowe: **Preferencje → Połącz konto Google** (może być inny adres niż konto FR-TECH; 1 konto Google = 1 konto FR-TECH).
3. **Zbiórka zdjęć → Nowa zbiórka → Dysk Google → Połącz**, folder, **Test połączenia**, zapis.
4. Link gościa w oknie prywatnym, wyślij JPEG, sprawdź folder na Dysku. Telefon nie otworzy `localhost`: do testu z innego urządzenia potrzebny wspólny adres HTTPS (zmienione origin, callbacki, linki).

## 4. Produkcja

1. Projekt Google Cloud, **Google Drive API** włączone, ekran zgody z zakresami jak wyżej, aplikacja opublikowana i zweryfikowana przed udostępnieniem wszystkim (w Testing tylko konta testowe). Linki do regulaminu i polityki prywatności: `https://fr-tech.pl/terms` i `https://fr-tech.pl/terms#privacy`.
2. Dwa klienci **Web application**:

   | Klient | Authorized redirect URI |
   | --- | --- |
   | Logowanie | `https://fr-tech.pl/Identity/Google/Callback` |
   | Dysk | `https://fr-tech.pl/PhotoDrop/connections/google/callback` |

3. `CONFIG_DIR/photodrop/appsettings.json` (fragment, reszta jak w szablonie; każdą wartość generuj osobno):

   ```json
   {
     "PhotoDropConfiguration": {
       "publicBaseUrl": "https://fr-tech.pl",
       "appOrigin": "https://fr-tech.pl",
       "redisConnectionString": "redis:6379",
       "pinTokenKey": "<32 bajty base64>",
       "providers": { "google": { "enabled": true, "useFake": false, "clientId": "<ID>", "clientSecret": "<SECRET>" } },
       "tokenEncryption": { "currentKeyId": "prod-v1", "keys": { "prod-v1": "<32 bajty base64>" } }
     }
   }
   ```

4. `CONFIG_DIR/identity/appsettings.json`:

   ```json
   {
     "GoogleLoginConfiguration": {
       "Enabled": true,
       "PublicOrigin": "https://fr-tech.pl",
       "ClientId": "<LOGIN_CLIENT_ID>",
       "ClientSecret": "<LOGIN_CLIENT_SECRET>",
       "KeyDirectory": "/var/lib/fr-tech/identity-keys"
     }
   }
   ```

   `KeyDirectory` = trwały wolumen zapisywalny przez Identity (klucze Data Protection ciasteczka przepływu Google; przy kilku replikach współdzielony).
5. `featureflags/appsettings.json`: `Dashboard` i `PhotoDrop` = `"true"` (PhotoDrop można zostawić wyłączony do czasu gotowego OAuth).
6. Reverse proxy przed `web`: zachowuje ścieżkę i query callbacków, przepuszcza WebSockety `/Notification/hub`, przyjmuje ciała ≥ 16 MB i przekazuje adres klienta w `X-Forwarded-For` (limity per IP w Gateway i PhotoDrop). `www` przekierowane na domenę kanoniczną; `publicBaseUrl` = `appOrigin` = ten sam adres bez ukośnika.

### Odbiór

1. `https://fr-tech.pl/healthz`, logowanie, flagi, mail rejestracyjny.
2. Logowanie Google: nowe konto, ponowne logowanie, łączenie z kontem hasłowym, odmowa zgody, konto zablokowane.
3. Kreator zbiórki: zgoda Dysku, folder, test połączenia, zapis. Link gościa w osobnej sesji, zdjęcie z telefonu, plik w folderze; PIN poprawny i błędny; restart PhotoDrop i ta sama zbiórka.
4. Awaria integracji: `providers.google.enabled: false` i odtworzenie PhotoDrop, albo cały moduł flagą `PhotoDrop`. Bazy i kluczy nie ruszać.

## 5. Typowe problemy

| Objaw | Przyczyna |
|---|---|
| `redirect_uri_mismatch` | adres w konsoli ≠ `publicBaseUrl` + ścieżka callbacku (http/https, `www`, końcowy `/`) albo zamienione dane klientów Logowanie/Dysk |
| „UseFake is allowed only in Development” przy starcie | `useFake: true` poza `Development` |
| Brak Dysku w kreatorze | `enabled: false` albo flaga `PhotoDrop` wyłączona |
| `SCOPE_MISMATCH` | klient ma szersze zakresy niż `drive.file` |
| Połączenie „wygasa” po tygodniu | ekran zgody w trybie Testing |
| Połączenie działa, zapis nie | Drive API niewłączone w projekcie |
| Wysyłka gościa blokowana przez CORS | `appOrigin` ≠ origin, na którym działa frontend |
| Błędy odszyfrowania po restarcie | zmieniony lub usunięty klucz z `tokenEncryption.keys` |
| Przycisk Google nie pojawia się | `/Identity/Google/Available` = `false`: brak `GoogleLoginConfiguration` albo `http://` poza `Development` |
| Limity „dziwne” przy kilku instancjach | brak `redisConnectionString` |
| HTTP 413 przy wysyłce | limit ciała na proxy przed PhotoDrop |

Pliki w repo: [ustawienia PhotoDrop](../microservices/PhotoDrop/PhotoDrop.Api/appsettings.json), [zakresy OAuth](../microservices/PhotoDrop/PhotoDrop.Infrastructure/Storage/ScopeRules.cs), [nginx](../frontend/docker/nginx/default.conf.template), [publikacja obrazów](../.github/workflows/publish-services.yml).
