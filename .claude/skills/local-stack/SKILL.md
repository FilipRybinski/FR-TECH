---
name: local-stack
description: Rebuild the local Docker stack (deploy/local, profile `apps`, http://localhost:8080) from the newest code - outdated images only, then health and log checks. Use after every finished implementation (backend or frontend) before reporting it done or asking the user to check it, and when asked to "zaktualizuj obrazy", "przebuduj stack/obrazy/dockera", "odśwież kontenery", "wrzuć zmiany na lokalny docker".
---

# Local stack: rebuild after changes

The user verifies implementations on the **full stack in Docker** (`deploy/local/docker-compose.yml`, profile `apps`; `LOCAL-SETUP.md` variant B): app http://localhost:8080 (nginx `web`), Gateway http://localhost:5080, services from images `fr-tech/<service>:local` and `fr-tech/web:local`. After a change the images are stale until rebuilt, so **every finished implementation ends with a rebuild**, without being asked.

## When

- Last step of any task that changed code in `microservices/`, `microservices-tests/` or `frontend/` (after the checks of `backend-testing` / frontend `testing` pass), before the final report.
- When the user asks to update the images or the stack.
- Not for docs or notes only, and not for `deploy/local/config/*` changes: config is mounted, so those need only `docker compose --profile apps restart <service>` (in `deploy/local`).

## How

Run from the repo root in Git Bash (Bash tool), in the background: a rebuild takes minutes (the images run unit tests, and the `web` image runs lint, tests, build, Knip and e2e).

```bash
bash .claude/skills/local-stack/rebuild.sh             # outdated images only (default)
bash .claude/skills/local-stack/rebuild.sh --dry-run   # what is outdated, nothing built
bash .claude/skills/local-stack/rebuild.sh identity web  # these services
bash .claude/skills/local-stack/rebuild.sh --all       # everything (e.g. base images, Docker cache cleared)
bash .claude/skills/local-stack/rebuild.sh --full-verify web  # web with the Nx cache ignored: every lint/test/build/e2e runs (before production)
```

The script:

1. finds outdated images: a source file newer than the image (`.NET`: the Api csproj and all its ProjectReferences transitively, its `microservices-tests/FrTech.<Svc>.Tests.Unit`, the Dockerfile, root build files; `web`: `frontend/`);
2. for `web`, runs `npx nx format:check --all` first: the image build fails on unformatted files (fix: `cd frontend && npx nx format:write`, then check `git diff` that only formatting changed);
3. `docker compose --profile apps up -d --build <outdated>` (recreates only those containers; infra and data volumes stay);
4. waits for `:8080/healthz` and `:5080/FeatureFlags/GetFeatureFlags`, lists containers, and greps the rebuilt services' logs for `fail:` / `crit:` / unhandled exceptions.

Exit codes: 0 ok; 1 Docker not running; 2 unknown service; 3 frontend not formatted; 4 build failed (read the failing step: a test, lint, e2e in the image); 5 stack unhealthy or errors in logs (`docker compose --profile apps logs <service>` in `deploy/local`).

## What is cached

- .NET images: layer order is csproj files, `dotnet restore` (NuGet cache mount, `sharing=locked`), then sources. A frontend-only change leaves every .NET layer CACHED; a source change reruns only the build, the tests of that service and publish. `.dockerignore` keeps `frontend/`, `docs/` and `scripts/` out of the context.
- `web` image: the Nx cache and its metadata (`.nx/cache`, `.nx/workspace-data`) are BuildKit cache mounts, so a change in one project reruns only the affected tasks. The cache mount is empty on a fresh builder (CI), where everything runs. `--full-verify` passes `NX_SKIP_CACHE=1` and runs everything: use it before production.
- NuGet: only the global package folder is cached (no lock files, no `Directory.Build.props`).

## Before running

- **Rider `Backend` (variant A) must not run at the same time**: both use the same RabbitMQ queues and databases. If ports 5165/5170 answer, tell the user and ask before going on.
- New migrations apply when the service starts. A new key in `appsettings.json` needs the same key in `deploy/local/config/<service>/appsettings.json` (it replaces the file in the image), otherwise the container starts without it.
- Google OAuth (login and Drive) lives in `deploy/local/config/{identity,photodrop}/appsettings.json` and survives rebuilds; `identity` and `photodrop` run in `Development` there (http://localhost callbacks). After a rebuild `curl http://localhost:8080/Identity/Google/Available` must say `true`.
- New service: add it to `deploy/local/docker-compose.yml` and to `DOTNET` in `rebuild.sh`.

## Report

Say which images were rebuilt and why, the result of the health check, and what the user can open now (http://localhost:8080). On a failure give the failing step with its output; never report the stack as updated when the script did not exit 0.
