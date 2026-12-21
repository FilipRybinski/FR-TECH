---
name: devops
description: Docker, Compose, nginx and CI/CD of FR-TECH - service Dockerfiles (multi-stage, tests in the image, non-root), the frontend image, deploy/local and deploy/production compose, healthchecks, networks, volumes, GitHub Actions publish on the prod branch, image names and rollback. Use when changing or reviewing a Dockerfile, compose file, nginx config, workflow or deploy step, or when a container misbehaves. For rebuilding the local stack after a change use local-stack.
---

# Docker and CI/CD

## What exists

- **Service images:** `microservices/<Svc>/<Svc>.Api/Dockerfile`, multi-stage: `sdk:11.0` build runs `dotnet restore`, **`dotnet test`** (the image fails on a red test), publish; final stage on the ASP.NET runtime as `USER $APP_UID`, ports 8080/8081. Build context = repository root.
- **Frontend image:** `frontend/Dockerfile`: `deps` (npm cache mount, Playwright Chromium) → `verify` (format check, lint, test, build, typecheck, deps, Knip, e2e) → `runtime` on `nginx-unprivileged` with a `HEALTHCHECK`; config `frontend/docker/nginx/default.conf.template` (SPA, proxy to the Gateway, headers, CSP).
- **Local stack:** `deploy/local/docker-compose.yml`, profile `apps`, images `fr-tech/<svc>:local`, databases `FrTech*`, config mounted from `deploy/local/config/<svc>/`. `deploy/` is excluded from git and holds real local secrets: never commit or print it.
- **Production:** `deploy/production` (config bind mounts override files in the image); steps in `docs/PRODUCTION-DEPLOYMENT.md`.
- **CI:** `.github/workflows/publish-services.yml` publishes images to ghcr.io on push/merge to `prod` only (composite actions in `.github/actions/`). Work goes `develop` → PR → `prod`.

## Rules

- Keep multi-stage builds; copy only what a stage needs; restore before copying sources so the layer cache holds. Pin base images to a major/minor tag.
- Runtime stages run non-root, expose only the service port, carry no SDK, tests or secrets. Secrets come from mounted config or env at run time, never `ARG`/`ENV` in the image.
- A new service: Dockerfile like the others, compose entry, Gateway route, `rebuild.sh` `DOTNET` list (`local-stack`), publish matrix in the workflow, secret in STATUS "To do" (`backend-architecture`, NEW-SERVICE).
- Healthchecks: the web image has one; services do not yet (audit recommendation § 4.2: `/health/ready` with Postgres, RabbitMQ, Redis, then `healthcheck` + `depends_on: condition: service_healthy`).
- Volumes hold data: never rename, remove or prune them (`down -v`, `volume rm/prune`, `system prune`) without the user's explicit consent; never privileged containers, host root or Docker socket mounts.
- Compose changes: `docker compose config -q` before use; check ports are bound to `127.0.0.1` where they need not be public.
- CI changes: actions pinned to a major version, least `permissions:`, no secrets echoed; never push to `prod` or trigger a publish - that is the user's step.

## Diagnose a container

`docker compose --profile apps ps`, `logs --tail 200 <svc>`, `docker stats --no-stream` (in `deploy/local`). Avoid `docker inspect` / `compose config` output in reports: they show environment values. Docker commands need the user's approval in agent sessions.

Rollback: redeploy the previous image tag (images are published per commit on `prod`); migrations run at start, so check a migration's `Down` before rolling back across it (`backend-data`). The `Down` of `Initial` deletes ALL tables of its context: it is never a rollback.
