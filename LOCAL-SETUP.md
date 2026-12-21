# FR-TECH: running and testing locally

Two variants, both on the same infrastructure in Docker (`deploy/local/docker-compose.yml`):

| Variant | When | Application |
|---|---|---|
| **A. Code from the IDE** | everyday work, debugging | http://localhost:4200 |
| **B. Whole stack in Docker** | checking the images before deployment | http://localhost:8080 |

Do not run both at once: they share databases and RabbitMQ queues, so a service from the IDE and one from Docker would take each other's messages.

## Requirements

- Docker Desktop
- .NET 11 SDK
- Node 24 (`nvm use 24.23.0`, file `frontend/.nvmrc`); the system Node 23 is too old for some of the tools

## A. Code from the IDE

1. Infrastructure (Postgres, RabbitMQ, Redis):
   ```powershell
   cd Y:\MyApp\deploy\local
   docker compose up -d
   ```
2. Backend: in Rider the **`Backend`** configuration (▶ next to the configuration list). It starts 7 services with the `http` profile (with PhotoDrop on :5250)
   (`.run/Backend*.run.xml`; the same set as a multi-launch profile in `FrTech.slnLaunch`).
   Without Rider: `dotnet run --project microservices/<X>/<X>.Api --launch-profile http` for each service.
3. Frontend:
   ```powershell
   cd Y:\MyApp\frontend
   nvm use 24.23.0
   npx nx serve web
   ```
4. http://localhost:4200. `nx serve` forwards `/Identity`, `/Notification` (with WebSocket), `/FeatureFlags`, `/PhotoDrop` to the Gateway on :5170.

Settings: each service's `appsettings.Development.json` and `microservices/Shared/Shared.Infrastructure/sharedSettings.Development.json`.
The services create their databases and run migrations at startup on their own.

## B. Whole stack in Docker

```powershell
cd Y:\MyApp\deploy\local
docker compose --profile apps up -d            # from the images that already exist
docker compose --profile apps up -d --build    # po zmianach w kodzie: zbuduj obrazy od nowa
docker compose --profile apps down             # stop (keeps the infrastructure: then `docker compose up -d`)
```

Faster: `bash .claude/skills/local-stack/rebuild.sh` (from the repo directory, Git Bash) rebuilds only images older than their sources, then checks `:8080` and `:5080` and the logs (`--dry-run` shows what is outdated, `--all` builds everything). Claude does this on its own after every finished change (skill `local-stack`).

- Configuration as in production (`ASPNETCORE_ENVIRONMENT=Production`), values in `deploy/local/config/`.
- The Gateway trusts `X-Forwarded-For` only from the proxies listed in `ForwardedHeadersConfiguration:TrustedProxies` (one hop). Local `deploy/local/config/gateway/appsettings.json` lists the compose network, for example `"ForwardedHeadersConfiguration": { "TrustedProxies": ["172.18.0.0/16"], "ForwardLimit": 1 }` (check the subnet with `docker network inspect fr-tech-local_default`). Without the section every client shares one rate-limit bucket and the Gateway logs a warning.
- Building an image runs the tests: backend unit tests, frontend lint, tests, build and e2e (a few minutes).
- The frontend image will not build if the files are not formatted. Before `--build`:
  `cd Y:\MyApp\frontend; npx nx format:write`.

## Addresses and ports

| What | Address |
|---|---|
| Application (A / B) | http://localhost:4200 / http://localhost:8080 |
| Gateway (A / B) | http://localhost:5170 / http://localhost:5080 |
| Service Swagger (A) | `http://localhost:<port>/swagger` |
| Identity / ActionTokens / Mailer / Notification / FeatureFlags (A) | 5165 / 5228 / 5169 / 5140 / 5289 |
| Postgres | `localhost:5432`, `postgres` / `postgres` |
| RabbitMQ (panel) | http://localhost:15672, `guest` / `guest` |
| Redis | `localhost:6379` |

## E-mails

Locally e-mails are not sent out: they are saved as `.eml` files (open one in a browser or Outlook and click the link).

| Variant | Directory |
|---|---|
| A | `microservices/Mailer/Mailer.Api/mail-pickup/` |
| B | `deploy/local/mail-pickup/` |

In variant B the Mailer container runs as `root` (`user: root` on the `mailer` service in `deploy/local/docker-compose.yml`): the image's own user (`app`, uid 1654) cannot write to the bind-mounted directory, which Docker Desktop on Windows creates owned by root, and every send then fails with "Access to the path '/app/mail-pickup/*.eml' is denied". This is for the local stack only; the production image is unchanged. If you recreate `deploy/local/docker-compose.yml` from a template, keep that line. It is the only bind mount the app containers write to.

Registration → e-mail with a confirmation link after about 2 s → click → sign-in. Without confirmation sign-in returns
`EmailNotConfirmed`. Registration, "Nie pamiętasz hasła?" and resending respond immediately; the e-mail is sent in the background
and arrives even when Mailer or ActionTokens was down for a moment.

### Real e-mails to Gmail

1. Google account: two-step verification, then *Security → App passwords* → new password (16 characters).
2. Mailer's `MailboxConfiguration`:
   ```json
   "Host": "smtp.gmail.com", "Port": 587,
   "Login": "adres@gmail.com", "Password": "<app password>",
   "SenderAddress": "adres@gmail.com", "PickupDirectory": ""
   ```
   Empty `PickupDirectory` = sending through SMTP.
   - B: in `deploy/local/config/mailer/appsettings.json` (outside git), then `docker compose --profile apps restart mailer`.
   - A: **not** in `appsettings.Development.json` (it is in git), but
     `dotnet user-secrets set "MailboxConfiguration:Password" "<password>" --project microservices/Mailer/Mailer.Api`
     (the same for `Host`, `Login`, `SenderAddress`; set `PickupDirectory` to an empty string).
3. Gmail always sends from the account's address, limit about 500 e-mails per day.

## Google sign-in and Google Drive (OAuth)

Google Cloud project `fr-tech-517012`, three "Web" OAuth clients (files `client_secret_*.json` in `deploy/local`, outside git):

| Client | Callback | Where it is set |
|---|---|---|
| `…-spi6…` | `http://localhost:8080/Identity/Google/Callback` | B: `deploy/local/config/identity/appsettings.json` → `GoogleLoginConfiguration` |
| `…-gp70…` | `http://localhost:8080/PhotoDrop/connections/google/callback` | B: `deploy/local/config/photodrop/appsettings.json` → `providers.google` (`useFake: false`) |
| `…-sun9…` | `http://localhost:4200/Identity/Google/Callback` | A: `dotnet user-secrets` of the `Identity.Api` project (`GoogleLoginConfiguration:*`) |

- In B the `identity` and `photodrop` containers run in `Development` (a callback over `http://localhost` is allowed only there), the config is also mounted as `appsettings.Development.json`. Config change: `docker compose --profile apps restart identity photodrop`, without building.
- A (Rider): PhotoDrop has no client for `:4200`, so Drive works there only on the fake cloud.
- The old `Uruchom-Google-Local.ps1` script (override in `%TEMP%` + `LOCAL_GOOGLE_*` variables) is unnecessary; `docker compose up` without it no longer disables Google.
- Consent screen in "Testing" mode: only accounts added as testers in Google Cloud can sign in.

## When something does not work

- **Port taken / service does not start:** the other variant is running. `docker compose --profile apps down` or stop `Backend` in Rider.
- **No e-mail:** check the directory from the table above, then the RabbitMQ panel (`*_error` queues) and the Mailer log.
- **Sign-in has no effect:** the `token` cookie is `Secure`; the browser accepts it only on `localhost`, not on `127.0.0.1` or an IP.
- **Clean database from scratch:** `docker compose down -v` in `deploy/local` (removes the Postgres and RabbitMQ volumes), then `docker compose up -d`.
- **Rider does not see the `Backend` configuration:** File → Reload All from Disk.

Deployment to a server: `deploy/README.md` (local folder, outside git).
