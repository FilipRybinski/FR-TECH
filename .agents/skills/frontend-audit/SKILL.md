---
name: frontend-audit
description: Run a full evidence-based audit of MyApp's Angular frontend for code quality, tests, accessibility, bundle size, performance, documentation, and dependencies. Use when asked for a full frontend audit or a release-readiness review.
---

# Frontend audit

1. Read `frontend/.claude/CLAUDE.md` and `docs/FRONTEND-NARZEDZIA.md`. Record the workspace revision, audit date, scope, and environment. Use the local stack to measure the current build. If the stack is unavailable, run the other checks and report what prevented the live measurements.
2. From `frontend/` run, one after another, and record each status and output: `npm run check` (format, lint, Vitest with fast-check and MSW, build, typecheck, API contracts, Dependency Cruiser, Knip), `npx nx e2e web-e2e` (Playwright including axe), `npm run docs` (Compodoc), `npm run storybook:build`, `npm run perf:bundle` (esbuild analysis) and `npm audit --json`. A failing step does not stop the others; a vulnerability finding fails the manifest audit.
3. Review the generated reports, including WCAG rule, selector, route, viewport and impact when axe reports a violation. Supplement automation with keyboard navigation, focus and escape behavior in dialogs, mobile reflow, and PL/EN and light/dark checks on the login, settings and guest upload flows. Use Playwright with mock users for destructive flows. Inspect Storybook for relevant component states.
4. Read the production bundle budget, and identify the largest modules with `bundle-report.mjs`. On an available local build check LCP, INP and CLS via `?web-vitals` using real interactions. Report measured route, device and conditions. A local sample is distinct from aggregate field data.
5. Present a prioritized list of reproducible findings with affected files or routes, evidence, impact and the smallest actionable change. Include stage statuses, test counts and report paths. State blocked or unverified scope explicitly. An audit request authorizes assessment and reporting. Apply fixes when the user requests changes. Keep audit artifacts in ignored output folders.

The audit is complete when each automated stage has a recorded status and each manual check has a result or a specific blocker.
