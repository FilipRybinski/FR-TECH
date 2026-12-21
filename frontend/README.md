# FR-TECH frontend

Angular 22 + Nx 24 + zard/ui + Tailwind CSS v4. Requires Node 24 LTS (`nvm use 24.23.0`).

```bash
npm install
npm start            # http://localhost:4200
npm run check        # lint, unit tests, build, typecheck
npm run e2e          # Playwright (first time: npx playwright install chromium)
npm run graph        # project graph
```

- `apps/web`: the application, `apps/web-e2e`: e2e tests
- `libs/shared/ui`: zard/ui components (`npm run ui:add -- <name>`)
- `libs/shared/theme`: design tokens and global styles, see `libs/shared/theme/README.md`
- Android / iOS apps (Capacitor): `npm run mobile:sync`, see `apps/web/MOBILE.md`

## Quick check (affected)

```bash
npm run check:affected   # only what changed since the last green run
npm run e2e:affected     # only the mocked e2e specs of the changed areas (--dry-run lists them)
npm run e2e:shard        # the full mocked e2e suite split over processes (--shards=N, default 2)
```

- The base is the local ref `refs/fr-tech/last-green`, moved to HEAD after a green `check:affected` on a clean working tree. Without it (first run) the full `npm run check` and e2e run.
- `tools/e2e-map.json` maps each project area to its specs; `npm run e2e:verify` fails when a spec is not listed. A change in shared/util libraries, the web app or the e2e support code runs the full suite.
- `e2e:shard` measured no gain over one process with the same total workers on this machine; it exists for CI-sized runners. The live suite (`nx run web-e2e:e2e-live`) is never cached or sharded.
- Before "done" and before production run the full `npm run check` and `npx nx e2e web-e2e`.

## Docker (hosting the PWA)

```bash
docker build -t fr-tech/web .     # runs ALL checks first (format, lint, unit, build, typecheck, deps, knip, e2e)
docker run -p 8080:8080 -e API_UPSTREAM=http://gateway:8080 fr-tech/web
```

- nginx (non-root) on port 8080, SPA fallback, `no-cache` for `index.html`/`ngsw*`/manifest, a year of cache for hashed bundles, `/healthz` for health checks.
- `/Identity`, `/FeatureFlags`, `/Mailer`, `/Notification` are proxied to `API_UPSTREAM` (the Gateway), so the app and API share one origin and the `token` cookie works.
- `DNS_RESOLVER` (default `127.0.0.11`, Docker's DNS) resolves `API_UPSTREAM`; change it outside Docker networks (e.g. Kubernetes: the `kube-dns` IP).
- Put it behind HTTPS (reverse proxy / load balancer): service workers and the `Secure` cookie need it.
- Config: `Dockerfile`, `docker/nginx/default.conf.template`.

Details and conventions for Claude Code: `.claude/CLAUDE.md` and `.claude/skills/`.
