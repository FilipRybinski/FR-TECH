---
name: ui-ux
description: UI/UX and accessibility rules for the FR-TECH web app - WCAG 2.2 AA (semantics, keyboard, focus, contrast, labels, target size), every view state (skeleton loading, empty, error, success feedback), responsive mobile-first layout, visual hierarchy and spacing with theme tokens and zard/ui, reduced motion, PL/EN texts. Use when building or changing any screen or component, reviewing UI, or fixing an accessibility finding.
---

# UI/UX and accessibility

Design source: `../docs/DESIGN.md` (§ 3 responsiveness, § 4 accessibility), the existing screens and the mockup of the task. Building blocks: `zard-ui` (components), `theme` (tokens), `angular-component` (states, skeletons), `motion` (motion).

## Every screen

- **States:** loading = skeleton shaped like the content (never a bare "Ładowanie…"), then fade in; **empty** = what it means + the next action; **error** = what happened in plain Polish + retry, field errors next to the field; **success** = visible feedback (snackbar or inline). Backend errors reach the snackbar through `apiErrorInterceptor` unless the screen shows them itself.
- **Layout:** mobile first (360 px), then tablet and desktop; no horizontal scroll at 320 px or 400 % zoom (reflow); spacing and type scale only from the theme tokens; one primary action per view.
- **Consistency:** an existing zard/ui component or a wrapper in `libs/shared/ui` before anything new; same wording for the same action across screens; texts in Transloco PL and EN.

## WCAG 2.2 AA checklist

1. Semantic HTML: landmarks (`header`, `nav`, `main`), one `h1` per page, headings in order, `button` for actions and `a` for navigation, lists and tables as such.
2. Every control has a visible label (or `aria-label` for icon buttons); errors linked with `aria-describedby`; required fields marked in text, not only colour.
3. Keyboard: everything reachable and usable with Tab/Shift+Tab/Enter/Space/Escape, logical order, no traps; dialogs and sheets trap focus and return it on close (zard/ui + CDK do this - do not break it).
4. Focus visible on every interactive element and never hidden behind sticky bars (2.4.11).
5. Contrast: text 4.5:1 (large 3:1), UI parts and focus rings 3:1, in light and dark themes.
6. Targets at least 24×24 px (2.5.8); no drag-only interaction without a click alternative (2.5.7).
7. Motion: respect `prefers-reduced-motion` (content visible without tweens); nothing flashes.
8. Dynamic changes announced: snackbar and live counters use `aria-live` polite; loading regions `aria-busy`.
9. Images: `alt` with meaning, `alt=""` for decoration; no text in images.
10. Language: `lang` follows the PL/EN switch.

## Verify

- `npm run test:a11y`: axe in Playwright (`apps/web-e2e/src/accessibility.spec.ts`); a new route or dialog gets a case there.
- Manual pass: keyboard only, 360 px width, 200 % zoom, dark theme, PL and EN.
- `zard-ui` MCP `get-audit-checklist` before reporting UI work done.
