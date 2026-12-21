---
name: quality-gate
description: The checks and self-review every FR-TECH change passes before it is reported done - which commands to run for backend, frontend, contracts and Docker, how to scale them to the size of the change, and the review checklist (correctness, design principles, dead code, security, tests that test behaviour, docs). Use at the end of every implementation or refactor, before saying "done", and when asked to review a diff or a branch.
---

# Quality gate

A change is done when the checks that cover it are green and the diff passed the review below. Failing or skipped checks are reported with their output, never hidden; tests and lint rules are not disabled to get green.

## 1. Run what the change touches

| Changed | Run (from) |
| --- | --- |
| C# in `microservices/` | `bash scripts/test-affected.sh` while working; `dotnet build FrTech.sln` and `dotnet test FrTech.sln` (root) before done; live check per `backend-testing` when HTTP, DB or messaging changed |
| Endpoint, DTO, OpenAPI shape | `npm run api:spec && npm run api:generate` in `frontend/`, then the frontend row |
| `frontend/` | `npm run check:affected` while working (affected projects and the e2e specs of the changed areas); the full `npm run check` before done; `npx nx e2e web-e2e` when a route or flow changed; `npm run test:a11y` for UI changes |
| Dockerfile, compose, nginx, CI | `docker compose config -q` in `deploy/local`; rebuild per `local-stack` (Docker commands need the user's approval) |
| Skills or agent instructions | `node .agents/sync-skills.mjs` (pre-commit runs `--check`) |
| Any finished code change | `local-stack` rebuild so the user can check http://localhost:8080 |

The `affected` commands are for the loop only. Before "done" and before production run the full gates: `npm run check`, `npx nx e2e web-e2e`, `dotnet test FrTech.sln` and `rebuild.sh` (`--full-verify web` before production).

Scale to the change: a typo in a doc needs no build; a shared library change needs the full `npm run check` or the whole solution test.

## 2. Review your own diff

Read `git diff` as a reviewer would, file by file:

- **Correct:** does it do what was asked, including edge cases (empty, null, max length, concurrent requests, other user's data, cancelled request)?
- **Fits the architecture:** layers and CQRS (`backend-architecture`), Nx boundaries (`nx-library`); no new pattern where the existing one works.
- **Simple:** KISS/YAGNI - no abstraction with one implementation and no second use planned, no config switch nobody sets, no speculative generality. DRY only for real duplication of knowledge, not for look-alike code.
- **Named and typed:** names say what, not how; no `any`, type assertions or `!` (frontend), no `dynamic`/`object` grab-bags (backend); generated contract types used directly.
- **Clean:** no dead code, commented-out code, leftover logs, unused imports/exports/packages (Knip and the compiler warnings say so).
- **Safe:** the `security` checklist for anything touching input, auth, files, outgoing HTTP or secrets.
- **Fast enough:** no N+1 or unbounded query (`backend-data`), no needless re-render or subscription leak (`angular-component`, `performance`); optimise from a measurement, not a guess.
- **Tested:** a new rule or branch has a test that fails without it; tests assert behaviour (HTTP result, rendered text, stored row), not private calls; no tests written only for coverage.
- **Documented:** HANDOFF contract entry, `docs/` page or skill updated where the behaviour they describe changed; no duplicate docs.

Fix what the review finds, rerun the affected checks, then report: what changed, how it was verified (commands and counts), what is open.

## Tools beside this skill

Claude Code `/code-review` and Codex `/review` give a second, independent pass on a diff; use them for larger changes. They do not replace the checks above.
