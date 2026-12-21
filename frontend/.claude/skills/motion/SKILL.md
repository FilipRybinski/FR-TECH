---
name: motion
description: Animations with Motion in this workspace - sections revealed on scroll, smooth scrolling to in-page anchors (routerLink + fragment), enter animations when a view or route parameter changes, and any new tween or timeline. Use when adding or changing an animation, a scroll effect or a link to a page section, or when a test fails because an element is hidden or mid-animation.
---

# Motion in FR-TECH

Use the helpers from @fr-tech/shared/ui/motion. Keep Motion imports in libs/shared/ui/src/lib/motion. The primary UI entry exports provideMotion for router scrolling via dynamic import. Verify lazy loading with npm run perf:bundle and inspect dist/apps/web/browser-stats.json.

## Recipes

**Sections that appear while scrolling** (landing page, CV):

```ts
constructor() {
  injectScrollReveal();
}
```

```html
<section id="how-it-works" data-reveal class="scroll-mt-4 ...">
  <h2 data-reveal-item>...</h2>
  @for (step of steps; track step.n) {
  <li data-reveal-item>...</li>
  }
</section>
```

`data-reveal` marks the section, which is the inView target. Its `data-reveal-item` children fade in and slide up one after another. A section without items animates as a whole. Each section animates once.

**Link to a section of a page**: a plain router link, nothing Motion-specific.

```html
<a routerLink="/" fragment="modules">...</a>
<section id="modules" class="scroll-mt-4">...</section>
```

The scroller tweens to the anchor and keeps the target's `scroll-mt-*` as the offset. Add the anchor name to `AppFragment` in `libs/shared/util-models/src/lib/routes.ts`. Back/forward and new pages restore their position instantly.

**Animation when a value changes** (a reused route component, a tab):

```ts
constructor() {
  injectEnterAnimation(this.current); // a signal or any () => value
}
```

Elements marked `data-motion` animate on the first render that has content, and again every time the trigger's value changes (`ModulePage` in `/app`).

## Rules for a new helper

- Use the timing and reduced motion check in motion-settings.ts. Leave content readable when observers are unavailable.
- Use prepareReveal for staggered opacity and translation. Restore original styles on completion, focus and cancellation. Disconnect observers and cancel animations on destroy.
- Cancel anchor scrolling on user input and new navigation. Preserve scroll margins and instant history restoration.

## Tests

Use mockReducedMotion and stub IntersectionObserver for scroll tests. Wait for inline opacity to clear. In apps/web-e2e/src/public.spec.ts check viewport and computed opacity after scrolling, and immediate content with reduced motion. Run npm run check and npx nx e2e web-e2e.
