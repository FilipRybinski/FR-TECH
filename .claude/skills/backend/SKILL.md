---
name: backend
description: Entry point for any backend work in FR-TECH (microservices/, .NET) - a new endpoint, use case, entity, migration, message, service, config change, bug fix or review. Gives the work order and says which backend skill owns each step. Use at the start of a backend task, before the specific skills.
---

# Backend in FR-TECH

A **router**: it orders the work and names the skill that owns each step. Rules live in those skills and in `AGENTS.md`; read them there, not from memory. Cross-agent state (what the frontend waits for, shared decisions, the contract) lives in `.claude/notes/HANDOFF.md`.

## 1. Pick the route

Match the task to a row, load every skill in the row, then follow the work order (section 2) for the steps the task touches.

| Task                                                       | Skills, in order                                                         |
| ---------------------------------------------------------- | ------------------------------------------------------------------------ |
| Design/spec changed (`.fr-tech-backend/BACKEND-CHANGELOG`) | `backend-sync` (it routes each item back to this table)                  |
| New endpoint or use case in an existing service            | `backend-architecture` → `backend-api` → `backend-testing`               |
| New or changed entity, column, index, migration            | `backend-data` → `backend-testing`                                       |
| Call to another service (HTTP), message, event, realtime   | `backend-messaging` → `backend-testing`                                  |
| New service                                                | `backend-architecture` (+ its `NEW-SERVICE.md`) → all of the above       |
| New config value, secret, Gateway route                    | `backend-architecture` (Configuration and deploy) → `security`           |
| Dockerfile, compose, nginx, CI, deploy                     | `devops`                                                                 |
| Auth, permissions, user input, upload, outgoing HTTP       | `security` + the skill of the layer                                      |
| Security review of a change, bug variants                  | `security` → `differential-review` / `variant-analysis`                  |
| Error code, validation rule, translated message            | `backend-api` → `backend-testing`                                        |
| Failing test, live E2E check                               | `backend-testing` (+ the skill of the code under test)                   |

No row fits: take the closest one and say which you chose.

## 2. Work order

Each step ends on its **done** line.

1. **Spec and handoff.** Read the task's section in `microservices/.fr-tech-backend/BACKEND-FR-TECH.md`, the matching mockup/SPEC section when a screen drives it, and `.claude/notes/HANDOFF.md` (Decisions win over both specs). Done: you can name every endpoint, its request and response fields, error codes and the open questions; open questions are asked, not guessed.
2. **Contract first** (`backend-api`). Write the request/response records and error codes before the logic. Done: each field the screen shows has a typed property, each failure the screen shows has a code.
3. **Domain and data** (`backend-data`). Entity with private setters and a constructor that enforces invariants; configuration; repository method; migration. Done: migration generated and its `Down` is runnable on a database with rows.
4. **Use case** (`backend-architecture`). Command/query record + handler, validator, exceptions, DI. Done: the controller only maps HTTP to a command/query and back.
5. **Integration** (`backend-messaging`), when the use case talks to another service. Done: the other side's contract is a `*.Contracts` record, never a reference to its Application project.
6. **Tests** (`backend-testing`). Unit tests for every rule and branch of the handler and validator. Done: every new rule has a test that fails without it.
7. **Verify** (`backend-testing`, then `quality-gate`). Build the solution, run all tests, run the flow live against Docker when HTTP, DB or messaging changed, review the diff with the `quality-gate` checklist (and `security` when the change touches auth, input or outgoing calls). Done: green and reviewed, or failures reported with output.
8. **Local stack** (`local-stack`). Rebuild the outdated images of `deploy/local` (`bash .claude/skills/local-stack/rebuild.sh`, in the background) so the user checks the change on http://localhost:8080. Done: the script exits 0, or its failing step is reported.
9. **Handoff and record.** Contract entry and board status in `HANDOFF.md`, spec discrepancies in its "Uwagi do designu"; `.claude/notes/STATUS.md` (CLAUDE.local.md rule); new secrets/config in STATUS "To do"; notify the `frontend-*` session with `SendMessage` pointing at the entry. Done: the frontend agent can build the screen from `HANDOFF.md` alone.

## 3. Keeping this router current

When a skill is added, renamed or removed in `.claude/skills/`: change it in the table above, in the work order step it belongs to, and in the skill table in `AGENTS.md`, then run `node .agents/sync-skills.mjs`. Rules stay in the skill itself; this file only names it.
