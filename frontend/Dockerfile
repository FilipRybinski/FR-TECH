# syntax=docker/dockerfile:1
#
# FR-TECH web app (PWA) served by nginx.
#
# Stages:
#   deps    - npm ci (cached as long as package*.json do not change)
#   verify  - all checks: format, lint, unit tests, build, typecheck,
#             Dependency Cruiser, Knip, Playwright e2e. Any failure stops the build.
#   runtime - nginx (non-root, port 8080) with the production build only.
#
# Build:  docker build -t fr-tech/web .                   (run in frontend/)
# Run:    docker run -p 8080:8080 -e API_UPSTREAM=http://gateway:8080 fr-tech/web

ARG NODE_VERSION=24.23.0
ARG NGINX_VERSION=1.29

# ---------------------------------------------------------------------------
FROM node:${NODE_VERSION}-bookworm AS deps
WORKDIR /app

ENV CI=true \
    HUSKY=0 \
    NX_DAEMON=false \
    NX_NO_CLOUD=true \
    NX_TUI=false \
    PLAYWRIGHT_BROWSERS_PATH=/ms-playwright

COPY package.json package-lock.json ./
RUN --mount=type=cache,target=/root/.npm \
    npm ci --no-audit --no-fund

# Chromium + its system libraries for the e2e tests.
RUN npx playwright install --with-deps chromium

# ---------------------------------------------------------------------------
FROM deps AS verify
# 1 = ignore the Nx cache (full verify): `docker build --build-arg NX_SKIP_CACHE=1`.
ARG NX_SKIP_CACHE=0
COPY . .

# Same checks as `npm run check`, then e2e. No git in the image, so formatting
# is checked on all files instead of the affected ones.
# The Nx cache and its metadata DB (.nx/workspace-data) are cache mounts (not part of the image): a change in one project reuses the
# results of the others. It is empty on a fresh builder (CI), where everything runs.
RUN npx nx format:check --all
RUN --mount=type=cache,id=fr-tech-nx,target=/app/.nx/cache \
    --mount=type=cache,id=fr-tech-nx-db,target=/app/.nx/workspace-data \
    npx nx run-many -t lint test build typecheck --outputStyle=static $([ "$NX_SKIP_CACHE" = 1 ] && echo --skip-nx-cache || true)
RUN npm run deps
RUN npm run knip
# CI=true: Playwright serves the production build (web:serve-static), not the dev server.
RUN --mount=type=cache,id=fr-tech-nx,target=/app/.nx/cache \
    --mount=type=cache,id=fr-tech-nx-db,target=/app/.nx/workspace-data \
    npx nx e2e web-e2e --outputStyle=static $([ "$NX_SKIP_CACHE" = 1 ] && echo --skip-nx-cache || true)

# ---------------------------------------------------------------------------
FROM nginxinc/nginx-unprivileged:${NGINX_VERSION}-alpine AS runtime

# Where nginx forwards the API (/Identity, /FeatureFlags, ...): the Gateway.
ENV API_UPSTREAM=http://gateway:8080 \
    DNS_RESOLVER=127.0.0.11

COPY docker/nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY --from=verify /app/dist/apps/web/browser /usr/share/nginx/html

EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
    CMD wget -q --spider http://127.0.0.1:8080/healthz || exit 1
