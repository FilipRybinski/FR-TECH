import { prepareReveal } from './reveal';
import { inView } from 'motion';
import {
  afterEveryRender,
  DestroyRef,
  ElementRef,
  inject,
} from '@angular/core';

import { MOTION, prefersReducedMotion } from './motion-settings';

/** Section revealed while scrolling; its `data-reveal-item` children stagger. */
const REVEAL_SECTION = '[data-reveal]';
const REVEAL_ITEM = '[data-reveal-item]';

/**
 * Scroll animation of a page: every element of the host marked with
 * `data-reveal` fades in and slides up once, when it scrolls into view
 * (also when a link scrolls to it, e.g. /#modules). Its children marked with
 * `data-reveal-item` follow one after another; without them the section
 * itself is animated. Skipped when the user prefers reduced motion.
 * Call in an injection context (a page component's constructor).
 *
 * Sections are picked up after every render, so content shown later (after
 * the translations load, inside @if) is animated too, each section once.
 */
export function injectScrollReveal(): void {
  const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  const prepared = new WeakSet<Element>();
  const cleanup = new Set<() => void>();

  afterEveryRender(() => {
    const sections = [
      ...host.querySelectorAll<HTMLElement>(REVEAL_SECTION),
    ].filter((section) => !prepared.has(section));
    if (sections.length === 0) {
      return;
    }
    sections.forEach((section) => prepared.add(section));
    if (prefersReducedMotion()) {
      return;
    }
    if (typeof IntersectionObserver === 'undefined') return;
    for (const section of sections) {
      const items = [...section.querySelectorAll<HTMLElement>(REVEAL_ITEM)];
      const reveal = prepareReveal(items.length ? items : [section]);
      const stop = inView(
        section,
        () => {
          reveal.play();
        },
        {
          margin: `0px 0px ${Math.round(-innerHeight * (1 - MOTION.revealStart))}px 0px`,
        },
      );
      cleanup.add(() => {
        stop();
        reveal.cancel();
      });
    }
  });
  inject(DestroyRef).onDestroy(() => cleanup.forEach((fn) => fn()));
}
