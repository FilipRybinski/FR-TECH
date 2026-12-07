# Wdrożenie MyApp na produkcję

Instrukcja dotyczy stosu Docker Compose/Portainer z nginx, Gateway, sześcioma serwisami aplikacyjnymi, PostgreSQL, RabbitMQ i Redis. PhotoDrop zapisuje zdjęcia na Dysku Google właściciela zbiórki. Logowanie Google i dostęp do Dysku są osobnymi przepływami OAuth.

## 1. Przygotowanie wydania

1. Na gałęzi roboczej uruchom `dotnet build MyApp.sln` i `dotnet test MyApp.sln`. W `frontend/` uruchom `npm ci`, `npm run check` i `npm run e2e`. Zapisz SHA wydania oraz wynik testów. Sprawdź listę zmian w migracjach.
2. Przygotuj preprodukcję z własnymi bazami, brokerem, domeną HTTPS i klientami OAuth. Użyj danych testowych.
3. Po opublikowaniu wydania przez workflow **Publish Services** w GHCR sprawdź komplet ośmiu obrazów z tego samego SHA. Rejestr ma układ `ghcr.io/<owner>/<repo>/<serwis>:sha-<pełny-commit>`. Dla prywatnych pakietów skonfiguruj w Portainerze odczyt GHCR lub użyj `docker login ghcr.io --password-stdin`. Workflow używa `REGISTRY_TOKEN` do publikacji. Klucze aplikacji dostarcza host przy starcie.
4. Przed aktualizacją zatrzymaj poprzedni Watchtower, jeśli działa. Wdrażaj wszystkie aplikacje z tym samym `APP_IMAGE_TAG`. Ustal poprzedni działający tag. Zrób kopię baz oraz konfiguracji i przeprowadź próbne odtworzenie przed migracją.

## 2. Host, domena i Docker

Na hoście Docker przygotuj `/opt/fr-tech/config` z układem `shared/sharedSettings.json` i `<serwis>/appsettings.json` dla Gateway, Identity, ActionTokens, Mailer, Notification, FeatureFlags i PhotoDrop. Szablony i mapowanie są w `deploy/production/`. Jeśli ten katalog jest wykluczony z Gita, przenieś go na host z zaufanej kopii. Pliki konfiguracyjne muszą być czytelne dla UID procesu odpowiedniego kontenera i chronione przed pozostałymi użytkownikami hosta. Ścieżki bind mountów odnoszą się do hosta Dockera.

Wskaż DNS `fr-tech.pl` na zewnętrzne reverse proxy z certyfikatem TLS. Przekieruj HTTP i alternatywne hosty na kanoniczne `https://fr-tech.pl`. Proxy kieruje ruch do `WEB_BIND_IP:WEB_PORT`, a web do `http://gateway:8080` w sieci Compose. Zachowuj ścieżkę i query string przy przekazywaniu żądań. Logi reverse proxy i dostawcy CDN powinny pomijać query string, nagłówki cookies i identyfikatory z linków zbiórek. Na wejściu odrzuć oczekiwane tylko wewnątrz nagłówki przekazane przez klienta i ustaw wartości `X-Forwarded-For` oraz `X-Forwarded-Proto` na podstawie rzeczywistego połączenia. Włącz WebSockety dla `/Notification/hub` i ustaw limit żądania co najmniej `16m` dla uploadów API. Przekierowanie do innego hosta musi zachować użyteczny URL przy zachowaniu zasad logowania.

Przykład zmiennych Portainera lub pliku środowiska hosta:

```dotenv
REGISTRY=ghcr.io/<owner>/<repo>
APP_IMAGE_TAG=sha-<pelny-commit>
CONFIG_DIR=/opt/fr-tech/config
IDENTITY_KEYS_DIR=/opt/fr-tech/identity-keys
POSTGRES_PASSWORD=<sekret-operatora-bazy>
RABBITMQ_USER=<konto-rabbitmq>
RABBITMQ_PASSWORD=<sekret-rabbitmq>
WEB_BIND_IP=127.0.0.1
WEB_PORT=8080
GATEWAY_BIND_IP=127.0.0.1
GATEWAY_PORT=5000
```

Dla reverse proxy na osobnym hoście ustaw konkretny prywatny adres `WEB_BIND_IP` i dopuść w zaporze tylko adres proxy. Panel RabbitMQ jest związany z loopback, a PostgreSQL i Redis korzystają z prywatnej sieci kontenerów. Przeglądarka korzysta z jednego originu. Bezpośredni port Gateway pozostaw w sieci administracyjnej. Natywny Capacitor wymaga oddzielnej weryfikacji sesji przed wystawieniem dla niego publicznego API.

## 3. PostgreSQL, broker i cache

1. Uruchom PostgreSQL, RabbitMQ i Redis. Przykład z CLI, z katalogu produkcyjnego:

   ```bash
   docker compose --env-file .env up -d postgres rabbitmq redis
   docker compose --env-file .env ps
   ```

2. Z konta operatora utwórz oddzielną rolę i bazę dla każdego serwisu z PostgreSQL. Potrzebują ich Identity, ActionTokens, Mailer, Notification i PhotoDrop. Dla każdej pary zastosuj tę samą procedurę, podstawiając właściwe nazwy i wprowadzając hasło interaktywnie przez `\password`:

   ```sql
   CREATE ROLE identity_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
   \password identity_app
   CREATE DATABASE "FrTechIdentity" OWNER identity_app;
   REVOKE CONNECT ON DATABASE "FrTechIdentity" FROM PUBLIC;
   GRANT CONNECT ON DATABASE "FrTechIdentity" TO identity_app;
   ```

   Powtórz dla pozostałych baz. Nazwy baz muszą odpowiadać `Database=` w plikach. Serwisy wykonują migracje przy starcie, dlatego rola każdego serwisu jest właścicielem jego własnej bazy i musi mieć uprawnienia DDL w używanym schemacie. Przy istniejącej bazie zweryfikuj własność istniejących tabel, sekwencji i schematu oraz możliwość wykonania migracji na kopii. Nie zmieniaj automatycznie właściciela wszystkich obiektów na klastrze. Sprawdź, czy rola PhotoDrop nie ma `CONNECT` do Identity.

3. W każdym odpowiednim pliku ustaw `PostgresConfiguration.connectionString`, np. `Host=postgres;Database=FrTechIdentity;Username=identity_app;Password=<sekret>;`. Dla bazy zarządzanej ustaw TLS z weryfikacją certyfikatu i nazwy hosta zgodnie z CA dostawcy. Chronione wolumeny i kopie obejmują całe dane, w tym nieszyfrowane pola użytkowników oraz historię i metadane zbiórek.
4. W `shared/sharedSettings.json` ustaw spójne wartości issuer/audience oraz osobne, losowe klucze JWT dla ruchu wewnętrznego i zewnętrznego. Ustaw `CookieSettingsConfiguration.Path=/` i pustą `Domain` dla ciasteczka ograniczonego do kanonicznego hosta. Skonfiguruj `RabbitMqConfiguration.Host` adresem brokera z właściwym kontem i vhostem. Hasła zawierające znaki zarezerwowane koduj zgodnie ze składnią URI, jeżeli są częścią URI brokera. W `RoutesConfiguration` użyj nazw kontenerów i portu `8080`.
5. W Gateway ustaw adresy YARP do Identity, FeatureFlags, Notification i PhotoDrop oraz Redis w `OutputCacheConfiguration.RedisConnectionString`. Ustaw `PhotoDropConfiguration.redisConnectionString`, np. `redis:6379`. Redis przechowuje stan operacji i limity, więc pozostaw go w odizolowanej sieci. Pliki logów, konfiguracja i panel Dockera powinny być dostępne tylko operatorom.

## 4. Mailer, konto administratora i flagi

- Ustaw host, port, konto SMTP, hasło, adres nadawcy i puste `MailboxConfiguration.PickupDirectory`. Mailer wymaga szyfrowania SMTP: implicit TLS na porcie 465 lub STARTTLS na pozostałych portach, zazwyczaj 587. Zweryfikuj domenę nadawcy i skonfiguruj SPF/DKIM/DMARC zgodnie z jego instrukcją.
- Ustaw linki konta w `AccountLinksConfiguration` Identity i publiczny adres w Mailerze na kanoniczny host. Przetestuj potwierdzenie, reset i wypisanie.
- Utwórz i potwierdź konto pierwszego administratora, wpisz jego adres do `AdministrationConfiguration.BootstrapAdministratorEmails`, odtwórz Identity i potwierdź rolę. Potem usuń adres z listy na hoście. Potwierdź, że panel administracyjny jest dostępny dla tej roli.
- `FeatureFlagsConfiguration.Dashboard` ustaw na `true`. Włącz `Management` zgodnie z przeznaczeniem środowiska. Włącz `PhotoDrop` po przeprowadzeniu prób z Google.

## 5. Google Cloud — osobne logowanie i Dysk

1. W Google Cloud utwórz lub wybierz projekt produkcyjny. Włącz **Google Drive API**. W Google Auth Platform ustaw branding, dane kontaktowe i odbiorców. W pilotażu zewnętrznym dodaj użytkowników testowych. Przed otwarciem dla wszystkich docelowych użytkowników sprawdź w konsoli wymagania publikacji i weryfikacji.
2. Utwórz dwóch klientów typu **Web application** i dokładnie zarejestruj poniższe adresy. W kliencie logowania używa się `openid email profile`. Połączenie Dysku używa `openid email https://www.googleapis.com/auth/drive.file` i dostępu offline. Środowiska testowe powinny mieć własnych klientów.

   | Klient | Produkcja | Lokalnie z Nx |
   | --- | --- | --- |
   | Logowanie Google | `https://fr-tech.pl/Identity/Google/Callback` | `http://localhost:4200/Identity/Google/Callback` |
   | Dysk Google | `https://fr-tech.pl/PhotoDrop/connections/google/callback` | `http://localhost:4200/PhotoDrop/connections/google/callback` |

3. W pliku Identity dodaj sekcję, uzupełniając pola właściwego klienta:

   ```json
   {
     "GoogleLoginConfiguration": {
       "Enabled": true,
       "PublicOrigin": "https://fr-tech.pl",
       "ClientId": "<LOGIN_CLIENT_ID>",
       "ClientSecret": "<LOGIN_CLIENT_SECRET>",
       "KeyDirectory": "/var/lib/myapp/identity-keys"
     }
   }
   ```

4. Przygotuj na hoście trwały katalog wskazany przez `IDENTITY_KEYS_DIR`, zapisywalny tylko przez UID Identity i operatora. UID sprawdzisz przez `docker run --rm --entrypoint id "$REGISTRY/identity:$APP_IMAGE_TAG" -u`. W kontenerze katalog montowany jest pod `/var/lib/myapp/identity-keys`. Przy wielu replikach Identity używaj wspólnego magazynu kluczy i zabezpiecz go na dysku oraz w kopiach.
5. Uzupełnij sekcję PhotoDrop. W osobnych poleceniach `openssl rand -base64 32` wygeneruj klucz PIN i klucz AES. Przy aktualizacji zachowaj dotychczasowe klucze i identyfikatory.

   ```json
   {
     "PhotoDropConfiguration": {
       "publicBaseUrl": "https://fr-tech.pl",
       "appOrigin": "https://fr-tech.pl",
       "redisConnectionString": "redis:6379",
       "pinTokenKey": "<KLUCZ_PIN_BASE64>",
       "providers": {
         "google": {
           "enabled": true,
           "useFake": false,
           "clientId": "<DRIVE_CLIENT_ID>",
           "clientSecret": "<DRIVE_CLIENT_SECRET>"
         }
       },
       "tokenEncryption": {
         "currentKeyId": "prod-v1",
         "keys": { "prod-v1": "<KLUCZ_AES_BASE64>" }
       }
     }
   }
   ```

   Scalisz przykłady z pełnymi ustawieniami danego serwisu. `publicBaseUrl` wyznacza callback i linki gości. `appOrigin` musi pasować do originu przeglądarki do poprawnego uploadu przez Drive. Przy rotacji AES dodaj kolejny klucz, przestaw `currentKeyId` i zachowaj starsze wpisy, dopóki istnieją dane zaszyfrowane starymi kluczami.

   [Google OAuth dla aplikacji serwerowych](https://developers.google.com/identity/protocols/oauth2/web-server) · [Zakresy Drive API](https://developers.google.com/workspace/drive/api/guides/api-specific-auth)

## 6. Start i odbiór

1. W Portainerze wczytaj produkcyjny Compose, skonfiguruj zmienne i wybierz **Deploy**. Z CLI uruchom `docker compose --env-file .env config --quiet`, następnie `docker compose --env-file .env pull` i `docker compose --env-file .env up -d`. Pełne wyjście `docker compose config` może zawierać sekrety.
2. Sprawdź `docker compose ps`, logi migracji i zależności oraz `https://fr-tech.pl/healthz`. Sprawdź, czy każdy kontener korzysta z planowanego tagu i czy infrastruktura nie jest dostępna z Internetu.
3. Przetestuj rejestrację, wiadomość w skrzynce, logowanie hasłem, „Zapamiętaj mnie”, odnowę sesji i wylogowanie. Sprawdź powiadomienia na żywo, panel administratora i statystyki. 
4. W Google sprawdź pierwsze logowanie po zgodzie na regulamin, powiązanie istniejącego konta w Preferencjach i odmowę zgody. Osobno utwórz zbiórkę, połącz Dysk, przetestuj folder i prześlij zdjęcie z telefonu z linku gościa. Sprawdź PIN, zamknięcie zbiórki i działanie po restarcie PhotoDrop.
5. Włącz ruch po odbiorze. Monitoruj błędy OAuth, kolejki `*_error`, połączenia baz i migracje. Przy problemach z Google porównaj pełny callback i origin oraz sprawdź uprawnienia klienta. Przy 413 sprawdź limity obu proxy.

## 7. Kopie, odtwarzanie i rotacja

- Regularnie rób `pg_dump -Fc` każdej bazy oraz osobną kopię ról lub skrypt ich odtworzenia. Przykład z hosta Linux przy dostępie operatora do kontenera: `docker compose exec -T postgres pg_dump -U postgres -Fc FrTechIdentity > FrTechIdentity.dump`. Uruchamiaj w chronionym katalogu, szyfruj i przenoś do magazynu kopii z osobnymi uprawnieniami. Zapisz plan retencji i monitoruj nieudane kopie.
- Przećwicz `pg_restore` do odseparowanej bazy i porównaj wybrane rekordy, logowanie oraz ponowne otwarcie zbiórki. Zachowaj razem właściwe wersje kluczy PhotoDrop, JWT i kluczy Identity. Same zdjęcia są w folderach właścicieli na Dysku Google i wymagają osobnej polityki kopii. [PostgreSQL pg_dump](https://www.postgresql.org/docs/17/app-pgdump.html)
- Jeśli poprzednie obrazy budowano z `*_SETTINGS` lub `SHARED_SETTINGS`, potraktuj użyte w nich wartości jak ujawnione i obróć poświadczenia. Usuń dostęp do starych artefaktów i cache po zachowaniu danych niezbędnych do odtworzenia. Rotacja JWT wyloguje użytkowników. Rotację kluczy AES wykonuj z zachowaniem możliwości odszyfrowania tokenów.
- Cofnięcie wydania polega na powrocie do poprzedniego `APP_IMAGE_TAG` i odtworzeniu usług z tym tagiem. Przed startem poprzedniej wersji sprawdź zgodność schematu. Przy niezgodnej migracji odtwórz bazę według przećwiczonej procedury i uwzględnij zapisy od chwili kopii.
- Wyniki przeglądu i ryzyka zależne od hosta opisuje [AUDYT-BEZPIECZENSTWA.md](AUDYT-BEZPIECZENSTWA.md).
