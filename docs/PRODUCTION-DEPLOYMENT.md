# Deploying FR-TECH to production

## k3s release promotion

The Portainer manifest lives at `infra/k3s/production.yaml` on the `deploy/prod` branch. Apply manifest changes directly on that branch. The manifest must contain one tagged GHCR image reference per service published by **Publish Services**. Configure the Portainer Kubernetes application to poll that branch and apply that path. Provide Kubernetes Secrets and GHCR pull credentials separately when required.

On `prod`, after all eight images publish successfully, **Promote images for Portainer** commits their common `sha-<full-commit>` tag to `deploy/prod` using the workflow token. The branch rules must permit the token to push to that branch. A rerun for an older commit is skipped once `prod` has advanced.

These instructions cover a Docker Compose/Portainer stack with nginx, the Gateway, six application services, PostgreSQL, RabbitMQ and Redis. PhotoDrop stores photos on the collection owner's Google Drive. Google sign-in and Drive access are separate OAuth flows.

## 1. Preparing the release

1. On the working branch run `dotnet build FrTech.sln` and `dotnet test FrTech.sln`. In `frontend/` run `npm ci`, `npm run check` and `npm run e2e`. Record the release SHA and the test results. Review the list of changes in the migrations.
2. Prepare a pre-production environment with its own databases, broker, HTTPS domain and OAuth clients. Use test data.
3. After the **Publish Services** workflow publishes the release to GHCR, check that all eight images from the same SHA are present. The registry layout is `ghcr.io/<owner>/<repo>/<service>:sha-<full-commit>`. For private packages configure GHCR read access in Portainer or use `docker login ghcr.io --password-stdin`. The workflow uses `REGISTRY_TOKEN` for publishing. The host supplies the application keys at startup.
4. Before the update stop the previous Watchtower if it is running. Deploy all applications with the same `APP_IMAGE_TAG`. Note the previous working tag. Back up the databases and the configuration and do a test restore before the migration.

## 2. Host, domain and Docker

On the Docker host prepare `/opt/fr-tech/config` with the layout `shared/sharedSettings.json` and `<service>/appsettings.json` for Gateway, Identity, ActionTokens, Mailer, Notification, FeatureFlags and PhotoDrop. Templates and the mapping are in `deploy/production/`. If that directory is excluded from Git, move it to the host from a trusted copy. The configuration files must be readable by the UID of the process of the corresponding container and protected from the other users of the host. Bind mount paths refer to the Docker host.

Point the DNS for `fr-tech.pl` at the external reverse proxy with a TLS certificate. Redirect HTTP and alternative hosts to the canonical `https://fr-tech.pl`. The proxy routes traffic to `WEB_BIND_IP:WEB_PORT`, and web routes to `http://gateway:8080` in the Compose network. Preserve the path and query string when forwarding requests. Logs of the reverse proxy and the CDN provider should omit the query string, cookie headers and identifiers from collection links. At the entry point drop client-supplied headers that are expected only internally, and set `X-Forwarded-For` and `X-Forwarded-Proto` from the actual connection. Disable response buffering for the SSE stream at `/Notification/hub` and set the request size limit to at least `16m` for API uploads. A redirect to another host must keep a usable URL while respecting the logging rules.

Example Portainer variables or host environment file:

```dotenv
REGISTRY=ghcr.io/<owner>/<repo>
APP_IMAGE_TAG=sha-<full-commit>
CONFIG_DIR=/opt/fr-tech/config
IDENTITY_KEYS_DIR=/opt/fr-tech/identity-keys
POSTGRES_PASSWORD=<database-operator-secret>
RABBITMQ_USER=<konto-rabbitmq>
RABBITMQ_PASSWORD=<rabbitmq-secret>
WEB_BIND_IP=127.0.0.1
WEB_PORT=8080
GATEWAY_BIND_IP=127.0.0.1
GATEWAY_PORT=5000
```

For a reverse proxy on a separate host set a specific private address in `WEB_BIND_IP` and allow only the proxy address in the firewall. The RabbitMQ management panel is bound to loopback, and PostgreSQL and Redis use the private container network. The browser uses a single origin. Keep the direct Gateway port on the administrative network. Native Capacitor requires separate session verification before a public API is exposed for it.

For Mailgun delivery history, copy the Mailer routes from the repository Gateway configuration into the mounted Gateway configuration and set the Mailer cluster address to `http://mailer:8080`. Set `MailgunWebhook:SigningKey` in the mounted Mailer configuration using Mailgun's HTTP webhook signing key. Configure a domain-level webhook for delivery, temporary failure and permanent failure pointing to `https://fr-tech.pl/Mailer/webhooks/mailgun`. In staging, send a test e-mail and verify that the event appears at `/app/admin/email-deliveries`.

## 3. PostgreSQL, broker and cache

1. Start PostgreSQL, RabbitMQ and Redis. CLI example, from the production directory:

   ```bash
   docker compose --env-file .env up -d postgres rabbitmq redis
   docker compose --env-file .env ps
   ```

2. From the operator account create a separate role and database for each service that uses PostgreSQL. Identity, ActionTokens, Mailer, Notification and PhotoDrop need them. For each pair apply the same procedure, substituting the right names and entering the password interactively with `\password`:

   ```sql
   CREATE ROLE identity_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
   \password identity_app
   CREATE DATABASE "FrTechIdentity" OWNER identity_app;
   REVOKE CONNECT ON DATABASE "FrTechIdentity" FROM PUBLIC;
   GRANT CONNECT ON DATABASE "FrTechIdentity" TO identity_app;
   ```

   Repeat for the other databases. Database names must match `Database=` in the files. The services run migrations at startup, so each service's role owns its own database and must have DDL privileges in the schema it uses. For an existing database verify ownership of the existing tables, sequences and schema, and that migrations can run on a copy. Do not automatically change the owner of all objects on the cluster. Check that the PhotoDrop role has no `CONNECT` to Identity.

3. In each relevant file set `PostgresConfiguration.connectionString`, e.g. `Host=postgres;Database=FrTechIdentity;Username=identity_app;Password=<secret>;`. For a managed database set TLS with certificate and host name verification according to the provider's CA. Protected volumes and backups cover all data, including unencrypted user fields and the history and metadata of collections.
4. In `shared/sharedSettings.json` set consistent issuer/audience values and separate, random JWT keys for internal and external traffic. Set `CookieSettingsConfiguration.Path=/` and an empty `Domain` for a cookie limited to the canonical host. Configure `RabbitMqConfiguration.Host` with the broker address, the right account and vhost. Encode passwords containing reserved characters according to URI syntax if they are part of the broker URI. Set `InternalGrpcConfiguration.IdentityAddress` and `InternalGrpcConfiguration.ActionTokensAddress` to the internal HTTPS origins of the two services. On each server configure Kestrel with the HTTP listener for existing traffic and a separate TLS listener for gRPC (`Kestrel:Endpoints:Grpc:Protocols=Http2`). Mount the server certificate and configure its path and password outside source control. The clients must trust its issuing CA and the certificate must match the name in the configured origin. Keep the gRPC listeners on the private network, outside the Gateway routes.
5. In the Gateway set the YARP addresses of Identity, FeatureFlags, Notification and PhotoDrop, and Redis in `OutputCacheConfiguration.RedisConnectionString`. Set `PhotoDropConfiguration.redisConnectionString`, e.g. `redis:6379`. Redis holds operation state and limits, so keep it in an isolated network. The Gateway defaults to one trusted hop and an empty `ForwardedHeadersConfiguration:TrustedProxies` list, which disables forwarded headers. For the production route (edge proxy → web nginx → Gateway), set `ForwardLimit` to 2 and list the IP of web nginx and the edge proxy address that nginx sees. Prefer explicit addresses, or a dedicated CIDR with just the intended proxies. The edge proxy replaces client-supplied forwarding headers with values from the connection, and nginx appends the edge peer address. Before release, test through the production TLS route from two independently routed clients. Confirm that each gets its own request budget and that Gateway and PhotoDrop record the expected client address. Restrict direct access to web nginx and Gateway to their intended upstream networks. Keep operator logs, configuration and the Docker panel restricted.

## 4. Mailer, administrator account and flags

- Set the host, port, SMTP account, password, sender address and an empty `MailboxConfiguration.PickupDirectory`. The Mailer requires SMTP encryption: implicit TLS on port 465 or STARTTLS on the other ports, usually 587. Verify the sender domain and configure SPF/DKIM/DMARC according to the provider's instructions.
- Set matching `SignInCodeIssuerAuthorizationConfiguration` sections in `MAILER_SETTINGS` and `IDENTITY_SETTINGS` and in their mounted service files. Use issuer `fr-tech-mailer`, audience `fr-tech-identity-sign-in-code`, and an independent random `SigningKey` of at least 32 bytes. Keep this key in those two services' settings. Drain outstanding code e-mails before replacing the Mailer and Identity images together. A request from before the Identity migration may need to be sent again. Confirm a fresh request sends one mail after both services are healthy.
- Set the account links in Identity's `AccountLinksConfiguration` and the public address in the Mailer to the canonical host. Set `CompleteSignUpUrl` to the canonical HTTPS origin at `/complete-sign-up` and `SignInUrl` to the same origin at `/login` before updating Identity. Keep `SignInCodeConfiguration.SignUpLinkEnabled` and `SignUpEnabled` false through acceptance. Coordinate Mailer, Identity, Gateway and frontend. Test registration, address change, reset and unsubscribe.
- Create and confirm the first administrator account, put its address in `AdministrationConfiguration.BootstrapAdministratorEmails`, recreate Identity and confirm the role. Then remove the address from the list on the host. Confirm that the administration panel is available to this role.
- Set `FeatureFlagsConfiguration.Dashboard` to `true`. Enable `Management` according to the purpose of the environment. Enable `PhotoDrop` after the Google trials.

## 5. Google Cloud — separate sign-in and Drive

1. In Google Cloud create or select the production project. Enable the **Google Drive API**. In Google Auth Platform set the branding, contact details and audience. For an external pilot add test users. Before opening to all intended users check the publishing and verification requirements in the console.
2. Create two clients of type **Web application** and register the addresses below exactly. The sign-in client uses `openid email`. The Drive connection uses `openid email https://www.googleapis.com/auth/drive.file` and offline access. Test environments should have their own clients.

   | Client | Production | Locally with Nx |
   | --- | --- | --- |
   | Google sign-in | `https://fr-tech.pl/Identity/Google/Callback` | `http://localhost:4200/Identity/Google/Callback` |
   | Google Drive | `https://fr-tech.pl/PhotoDrop/connections/google/callback` | `http://localhost:4200/PhotoDrop/connections/google/callback` |

3. In the Identity file add the section, filling in the fields of the right client:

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

4. Prepare a persistent directory pointed to by `IDENTITY_KEYS_DIR`, writable only by the Identity UID and the operator. Check the UID with `docker run --rm --entrypoint id "$REGISTRY/identity:$APP_IMAGE_TAG" -u`. In the container mount it at `/var/lib/fr-tech/identity-keys`. Identity fails at startup in `Production` with an `InvalidOperationException` naming `GoogleLoginConfiguration:KeyDirectory` if that setting is empty, even when Google sign-in is off. Local Development may use the database. All Identity replicas must use the same persistent ring protected on disk and in backups.
5. Fill in the PhotoDrop section. Generate the PIN key and the AES key with separate `openssl rand -base64 32` commands. When updating, keep the existing keys and identifiers.

   ```json
   {
     "PhotoDropConfiguration": {
       "publicBaseUrl": "https://fr-tech.pl",
       "appOrigin": "https://fr-tech.pl",
       "redisConnectionString": "redis:6379",
       "pinTokenKey": "<PIN_KEY_BASE64>",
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
         "keys": { "prod-v1": "<AES_KEY_BASE64>" }
       }
     }
   }
   ```

   Merge the examples with the full settings of the given service. `publicBaseUrl` determines the callback and guest links. `appOrigin` must match the browser origin for uploads through Drive to work. When rotating AES, add another key, switch `currentKeyId` and keep the older entries as long as there is data encrypted with the old keys.

   [Google OAuth for web server applications](https://developers.google.com/identity/protocols/oauth2/web-server) · [Drive API scopes](https://developers.google.com/workspace/drive/api/guides/api-specific-auth)

## 6. Startup and acceptance

1. In Portainer load the production Compose file, configure the variables and choose **Deploy**. From the CLI run `docker compose --env-file .env config --quiet`, then `docker compose --env-file .env pull` and `docker compose --env-file .env up -d`. The full output of `docker compose config` may contain secrets.
2. Check `docker compose ps`, the migration and dependency logs, and `https://fr-tech.pl/healthz`. Check that every container uses the planned tag and that the infrastructure is not reachable from the Internet.
3. Test sign-up, the message in the mailbox, password sign-in, sign-in with a code from e-mail (request, mail, the six digits, a second use of the same code refused), "Zapamiętaj mnie", session renewal and sign-out. Check live notifications, the administrator panel and statistics. 
4. In Google check the first sign-in after accepting the terms of service, linking an existing account in "Preferencje" and refusing consent. Separately create a collection, connect Drive, test the folder and upload a photo from a phone via the guest link. Check the PIN, closing the collection and behaviour after a PhotoDrop restart.
5. Enable traffic after acceptance. Monitor OAuth errors, `*_error` queues, database connections and migrations. For problems with Google compare the full callback and origin and check the client's permissions. On 413 check the limits of both proxies.

## 7. Backups, restore and rotation

- Regularly run `pg_dump -Fc` of every database and keep a separate backup of the roles or a script to recreate them. Example from a Linux host with operator access to the container: `docker compose exec -T postgres pg_dump -U postgres -Fc FrTechIdentity > FrTechIdentity.dump`. Run it in a protected directory, encrypt it and move it to backup storage with separate permissions. Record the retention plan and monitor failed backups.
- Identity keys (`IDENTITY_KEYS_DIR`) protect TOTP secrets and the keys of sign-in codes. Back up the key ring separately from the database. To move keys from the database, stop all Identity replicas and take separate protected backups. Export each raw `Xml` value of `"DataProtectionKeys"` to its own `<FriendlyName>.xml` in the new directory (`FriendlyName` already includes `key-` for normal keys). Preserve all entries, including revocations, and keep the application name `FrTech.Identity`. Check volume permissions and restart with the directory configured. Verify password plus TOTP on a test account that enrolled before the move and repeat after another restart. Remove the old database rows only after verifying the exported ring and confirming no replicas use the database provider. Retain the protected backup for rollback and review retention of older database and RabbitMQ backups and `*_error` queues.
- Practise `pg_restore` into an isolated database and compare selected records, sign-in and reopening a collection. Keep the matching versions of the PhotoDrop keys, JWT keys and Identity keys together. The photos themselves are in the owners' folders on Google Drive and need a separate backup policy. [PostgreSQL pg_dump](https://www.postgresql.org/docs/17/app-pgdump.html)
- If previous images were built with `*_SETTINGS` or `SHARED_SETTINGS`, treat the values used in them as disclosed and rotate the credentials. Remove access to old artifacts and caches after keeping the data needed for restore. JWT rotation will sign users out. Rotate the AES keys while preserving the ability to decrypt tokens.
- Rolling back a release means returning to the previous `APP_IMAGE_TAG` and recreating the services with that tag. Before starting the previous version check schema compatibility. With an incompatible migration restore the database according to the practised procedure and account for writes made since the backup.
- Review results and host-dependent risks are described in [SECURITY-AUDIT.md](SECURITY-AUDIT.md).

## 8. Before the first production release (operator checklist)

Each item below is open until the owner confirms it. Nothing here has been done on production.

- [ ] **Administrator e-mail** (`AdminContactConfiguration:Email`): fill in the address for "Napisz do administratora". Until then the link is hidden. The screen says the answer takes up to seven working days.
- [ ] **Operator address**: fill in the postal address of FR-TECH (fr-tech.pl) for the legal pages. It is currently **[do uzupełnienia przed produkcją]**.
- [ ] **PhotoDrop data**: confirm there is no PhotoDrop data that `scripts/align-photodrop.sh` would change. Run it only with `CONFIRM_EVENTS` listing the collections whose Drive folder never changed.
- [ ] **Deploy order**: Mailer, then Identity (for the sign-in code and the end reminder), then PhotoDrop, then Notification (see [ARCHITECTURE.md](ARCHITECTURE.md) § 3.2 and § 5).
- [ ] **Google**: check the real account chooser and the production OAuth client. Local tests use a stub only.
- [ ] **Accessibility**: a screen-reader check (NVDA) and a phone check are still open.
- [ ] **Known limits**: read the list in [ARCHITECTURE.md](ARCHITECTURE.md) § 9 before you accept the release.
