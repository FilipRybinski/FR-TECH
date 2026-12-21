---
name: frontend
description: Entry point for any frontend work in FR-TECH (frontend/) - a new screen, feature, component, route, form, API integration, refactor, bug fix or review. Gives the work order and says which project skills to load at each step. Use at the start of a frontend task, before the specific skills.
---

# Frontend in FR-TECH

A **router**: it orders the work and names the skill that owns each step. The rules live in those skills and in `frontend/AGENTS.md` (stack, commands, global rules); read them there, not from memory.

## 1. Pick the route

Match the task to a row, load every skill in the row, then follow the work order (section 2) for the steps the task touches.

| Task                                               | Skills, in order                                                                                |
| -------------------------------------------------- | ----------------------------------------------------------------------------------------------- |
| New screen / page / route                          | `nx-library` → `angular-component` → `zard-ui` → `ui-ux` → `theme` → `seo` (public) → `testing` |
| New component in an existing lib                   | `angular-component` → `zard-ui` → `ui-ux` → `testing`                                           |
| Form (login, register, settings...)                | `angular-component` (Signal Forms, Zod Mini) → `zard-ui` → `testing`                            |
| Backend API integration, server data               | `nx-library` (data-access) → `angular-component` (TanStack Query, Zod) → `testing`              |
| Global client state (theme, language, session)     | `angular-component` (NgRx SignalStore + Events) → `testing`                                     |
| Applying FR-TECH design, colors, fonts, dark mode  | `../docs/DESIGN.md` → `theme` → `zard-ui`                                                       |
| Animation, scroll reveal, link to a page section   | `motion` → `performance` → `testing`                                                            |
| Public page head: titles, meta, sitemap, prerender | `seo` → `testing`                                                                               |
| SEO problem: page not indexed, ranking, audit      | `seo-audit` → `seo`                                                                             |
| Angular API you are unsure about                   | `angular-developer` (+ angular-cli MCP docs) → `angular-component`                              |
| Slow / janky app, bundle budget warning            | `performance`                                                                                   |
| "deprecated" in a log, dependency upgrade          | `deprecations` → `nx-workspace` (migrations)                                                    |
| Moving code, new domain, "where does this go?"     | `nx-library` → `nx-generate`                                                                    |
| Running or debugging a task, failing nx command    | `nx-run-tasks` / `nx-workspace`                                                                 |
| New Nx plugin or framework support                 | `nx-plugins`                                                                                    |
| Failing test                                       | `testing` (+ the skill of the code under test)                                                  |

No row fits: take the closest one and say which you chose.

## 2. Work order

Each step ends on its **done** line.

1. **Spec and handoff.** For an app screen, read `../docs/DESIGN.md` (theme, responsiveness, accessibility), the spec or mockup the user gave for it, look at the closest existing screen, and read `../.claude/notes/HANDOFF.md` (board, contract changes, decisions: they win over any spec). Done: you can name the route, the layout it sits in, the states (loading with a skeleton, see `angular-component` "Loading states"; empty, error, light/dark, mobile), the texts it shows, and whether the backend part is `B: done`; when it is not, the screen is built on a mock and the gap is a HANDOFF row.
2. **Placement** (`nx-library`). Decide the lib by domain and type; create it with `nx-generate` when it does not exist. Done: every new file has a lib whose tags allow the imports it needs.
3. **Data** (`angular-component`, Data and state). every response parsed with its generated schema from `@fr-tech/shared/util-api-contracts/<service>/{types,zod}` (run `npm run api:spec && npm run api:generate` when the backend changed; docs/API-CONTRACTS.md), error codes from the HANDOFF contract entry; API service + query keys + `queryOptions` in data-access, store only for global client state. Done: components read server data only through `injectQuery` / `injectMutation`, and every error code from the entry has a translated message.
4. **UI** (`angular-component` + `zard-ui` + `ui-ux` + `theme`). Look up each zard component's API before using it; colors only through tokens; texts in Transloco JSON (PL and EN). Done: no raw text, hex or palette color in the new templates, and both themes and the mobile width look right.
5. **Motion and public pages**, when the screen has them: `motion` for animation, `seo` for a public route. Done: reduced motion shows the content without tweens; a public route has its title, description and sitemap entry.
6. **Tests** (`testing`). Unit/component specs for the new behaviour; e2e when a route or user flow changed. Done: every new component, service, store and route has a spec that fails without the change.
7. **Verify** (`testing`, Before finishing, then root `quality-gate`; root `security` when auth, input or storage changed). Run `npm run check`, plus `npx nx e2e web-e2e` for route or flow changes. Then rebuild the local Docker stack with the root skill `local-stack` (`bash ../.claude/skills/local-stack/rebuild.sh` from `frontend/`, in the background): the user checks changes on http://localhost:8080. Done: all green and the script exits 0, or failures reported with their output.
8. **Record.** Update `../.claude/notes/STATUS.md` after a larger change (root `CLAUDE.local.md`), and any skill whose rule the work changed. In HANDOFF: `F: done (date)` on the board and the contract entry, spec errors in "Uwagi do designu", a backend gap as a new row with `B: todo` (and a `SendMessage` to the backend session pointing at it). Done: no skill describes the old behaviour, and the HANDOFF board matches the code.

## 3. Tools beside the skills

- **angular-cli MCP**: `get_best_practices` before writing Angular code, `search_documentation` for Angular APIs.
- **nx-mcp**: project graph, targets, `nx_docs`.
- **zard-ui MCP**: `search-components`, `get-component-docs`, `get-audit-checklist` before reporting UI work done.

## 4. Keeping this router current

This file is the map of the frontend skills. When a skill is added, renamed or removed in `.claude/skills/`:

- add, rename or remove it in the table in section 1, in every row whose task it serves, and in the work order step it belongs to;
- keep the rules in the skill itself; this file only names it and says when;
- update the skill table in `frontend/AGENTS.md` and run `node .agents/sync-skills.mjs` from the repository root (Codex pointers).
