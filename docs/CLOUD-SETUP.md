# Google: sign-in and Drive (photo collection), locally and in production

PhotoDrop is the **"Zbiórka zdjęć"** (photo collection) module. The organizer connects their own Google Drive through OAuth, and guests open the `/e/{code}` link and upload photos straight to the organizer's folder. Sign-in with Google (Identity) is a **separate consent and a separate OAuth client**. Only Google Drive is supported (the Dropbox and OneDrive code was removed on 2026-12-07).

How it all works (architecture, security): [ARCHITECTURE.md](ARCHITECTURE.md). Deploying the whole stack: [PRODUCTION-DEPLOYMENT.md](PRODUCTION-DEPLOYMENT.md). Running locally: [LOCAL-SETUP.md](../LOCAL-SETUP.md).

## 1. How it works

- In the wizard (step 2) the organizer signs in to Google (OAuth 2 + PKCE). PhotoDrop receives a **refresh token**, encrypts it with AES-256-GCM (`tokenEncryption`) and stores it in the `FrTechPhotoDrop` database. We do not store photos on our side.
- Return from the consent screen: `{publicBaseUrl}/PhotoDrop/connections/google/callback`, then a redirect to `{appOrigin}/app/photo-drop/...`.
- The guest uploads the file **from the browser straight to Drive** (resumable session, 8 MiB chunks). Google receives `appOrigin` as the session origin so that the browser can do the PUT (CORS).
- Scopes: `openid`, `email`, `https://www.googleapis.com/auth/drive.file` (only files and folders created by the application). Consent with a broader scope is rejected (`SCOPE_MISMATCH`) and revoked.
- Redis holds the OAuth state, upload state, the access token cache and the limit counters. Empty Redis address = memory of a single instance.

## 2. `PhotoDropConfiguration` configuration

Template: `microservices/PhotoDrop/PhotoDrop.Api/appsettings.json`; locally `deploy/local/config/photodrop/appsettings.json`; production `deploy/production/config/photodrop/appsettings.json` (mounted in place of `appsettings.json`), GitHub secret `PHOTODROP_SETTINGS`.

| Key | Meaning | Locally | Production |
|---|---|---|---|
| `publicBaseUrl` | public address: guest links `/e/{code}` and the OAuth callback | `http://localhost:4200` (Nx) / `:8080` (Docker) | `https://fr-tech.pl` |
| `appOrigin` | frontend origin (return after consent, CORS of the Google session) | as above | `https://fr-tech.pl` |
| `providers.google.enabled` | Drive visible in the wizard | `true` | `true` after testing |
| `providers.google.useFake` | fake cloud. **`Development` only**, otherwise the service will not start | `true` (Nx) / `false` (Docker, real Drive) | `false` |
| `providers.google.clientId` / `clientSecret` | the "Drive" OAuth client | from the console | from the console |
| `tokenEncryption.currentKeyId` + `keys` | AES keys for refresh tokens: id → base64 of 32 bytes | `dev1` | your own, secret |
| `pinTokenKey` | HMAC for PIN tokens (base64, 32 bytes); empty = derived from `tokenEncryption` | empty | set it |
| `redisConnectionString` | see § 1 | empty | `redis:6379` |
| `limits.*`, `jobs.*` | guest limits (among others `PinAttempts` 5/device, `PinAttemptsPerIp` 30/event) and periodic jobs | defaults | defaults |

32-byte key: `openssl rand -base64 32` or `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`.

**AES key rotation:** add a new entry to `keys`, switch `currentKeyId`, **do not delete** the old one (existing tokens are encrypted with it). A lost key = organizers connect Drive again from scratch. Changing `pinTokenKey` invalidates issued PIN tokens.

## 3. Locally

**Nx + Rider (variant A):** the `http` profile runs the services as `Development`; PhotoDrop's `appsettings.Development.json` has `useFake: true`. The consent simulator (`/PhotoDrop/dev/fake-oauth/google/authorize`) also lets you check refusal and a too-broad scope; folders with `[full]`, `[nowrite]`, `[blocked]` in the name simulate test errors.

**Docker (variant B, `deploy/local`, http://localhost:8080):** `identity` and `photodrop` run in `Development` (Google accepts `http://localhost` only there); the configuration from `deploy/local/config/{identity,photodrop}` survives image rebuilds. The real Drive is enabled (`useFake: false`).

### OAuth clients (Google Cloud, test project)

1. **APIs & Services → Library:** enable the **Google Drive API**.
2. **Google Auth Platform:** Branding (name, e-mails), Audience **External**, status **Testing**, your addresses in **Test users**. Data Access: `openid`, `email`, `profile`, `.../auth/drive.file`.
3. **Clients → Create client → Web application**, one per use:

   | Client | Authorized redirect URI | Where it is entered |
   | --- | --- | --- |
   | Sign-in, Docker | `http://localhost:8080/Identity/Google/Callback` | `deploy/local/config/identity/appsettings.json` → `GoogleLoginConfiguration` |
   | Drive, Docker | `http://localhost:8080/PhotoDrop/connections/google/callback` | `deploy/local/config/photodrop/appsettings.json` → `providers.google` |
   | Sign-in, Nx (:4200) | `http://localhost:4200/Identity/Google/Callback` | `dotnet user-secrets` of the `Identity.Api` project |

   Exactly this spelling, without a trailing slash. In Testing mode the Drive refresh token may expire after 7 days.

After a configuration change: `docker compose --profile apps up -d --force-recreate identity photodrop` (in `deploy/local`), then `curl http://localhost:8080/Identity/Google/Available` → `true`.

### End-to-end trial

1. On `/login` tick the consent, **"Zaloguj się przez Google"** with a test account → dashboard. Sign out and sign in again with the same account (the same FR-TECH account).
2. Password account: **"Preferencje" → "Połącz konto Google"** (it may be a different address than the FR-TECH account; 1 Google account = 1 FR-TECH account).
3. **"Zbiórka zdjęć" → "Nowa zbiórka" → "Dysk Google" → "Połącz"**, folder, **"Test połączenia"**, save.
4. Guest link in a private window, upload a JPEG, check the folder on Drive. A phone will not open `localhost`: testing from another device needs a shared HTTPS address (changed origin, callbacks, links).

## 4. Production

1. Google Cloud project, **Google Drive API** enabled, consent screen with the scopes as above, the app published and verified before it is made available to everyone (in Testing only test accounts). Links to the terms of service and the privacy policy: `https://fr-tech.pl/terms` and `https://fr-tech.pl/terms#privacy`.
2. Two **Web application** clients:

   | Client | Authorized redirect URI |
   | --- | --- |
   | Sign-in | `https://fr-tech.pl/Identity/Google/Callback` |
   | Drive | `https://fr-tech.pl/PhotoDrop/connections/google/callback` |

3. `CONFIG_DIR/photodrop/appsettings.json` (excerpt, the rest as in the template; generate every value separately):

   ```json
   {
     "PhotoDropConfiguration": {
       "publicBaseUrl": "https://fr-tech.pl",
       "appOrigin": "https://fr-tech.pl",
       "redisConnectionString": "redis:6379",
       "pinTokenKey": "<32 bytes base64>",
       "providers": { "google": { "enabled": true, "useFake": false, "clientId": "<ID>", "clientSecret": "<SECRET>" } },
       "tokenEncryption": { "currentKeyId": "prod-v1", "keys": { "prod-v1": "<32 bytes base64>" } }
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

   `KeyDirectory` = a persistent volume writable by Identity (Data Protection keys: the Google flow cookie, the TOTP secrets and the sign-in code keys; shared when there are several replicas; required in production, because with an empty value the keys stay in the Identity database next to the data they protect).
5. `featureflags/appsettings.json`: `Dashboard` and `PhotoDrop` = `"true"` (PhotoDrop can stay disabled until OAuth is ready).
6. Reverse proxy in front of `web`: preserves the path and query of callbacks, streams SSE without buffering for `/Notification/hub`, accepts bodies ≥ 16 MB and forwards the client address in `X-Forwarded-For` (per-IP limits in the Gateway and PhotoDrop). `www` redirected to the canonical domain; `publicBaseUrl` = `appOrigin` = the same address without a trailing slash.

### Acceptance

1. `https://fr-tech.pl/healthz`, sign-in, flags, sign-up e-mail.
2. Google sign-in: new account, signing in again, linking to a password account, refusing consent, blocked account.
3. Collection wizard: Drive consent, folder, connection test, save. Guest link in a separate session, photo from a phone, file in the folder; correct and wrong PIN; PhotoDrop restart and the same collection.
4. Integration failure: `providers.google.enabled: false` and recreating PhotoDrop, or the whole module via the `PhotoDrop` flag. Do not touch the database or the keys.

## 5. Common problems

| Symptom | Cause |
|---|---|
| `redirect_uri_mismatch` | the address in the console ≠ `publicBaseUrl` + callback path (http/https, `www`, trailing `/`) or the Sign-in/Drive client credentials are swapped |
| "UseFake is allowed only in Development" at startup | `useFake: true` outside `Development` |
| No Drive in the wizard | `enabled: false` or the `PhotoDrop` flag is disabled |
| `SCOPE_MISMATCH` | the client has broader scopes than `drive.file` |
| The connection "expires" after a week | consent screen in Testing mode |
| The connection works, saving does not | Drive API not enabled in the project |
| Guest upload blocked by CORS | `appOrigin` ≠ the origin the frontend runs on |
| Decryption errors after a restart | a changed or deleted key in `tokenEncryption.keys` |
| The Google button does not appear | `/Identity/Google/Available` = `false`: missing `GoogleLoginConfiguration` or `http://` outside `Development` |
| "Strange" limits with several instances | missing `redisConnectionString` |
| HTTP 413 on upload | body size limit on the proxy in front of PhotoDrop |

Files in the repo: [PhotoDrop settings](../microservices/PhotoDrop/PhotoDrop.Api/appsettings.json), [OAuth scopes](../microservices/PhotoDrop/PhotoDrop.Infrastructure/Storage/ScopeRules.cs), [nginx](../frontend/docker/nginx/default.conf.template), [image publishing](../.github/workflows/publish-services.yml).
