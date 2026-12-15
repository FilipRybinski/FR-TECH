import { prepareReveal } from './reveal';
import {
  afterEveryRender,
  DestroyRef,
  ElementRef,
  inject,
} from '@angular/core';

import { prefersReducedMotion } from './motion-settings';

/** Attribute that marks the elements animated by injectEnterAnimation. */
const MOTION_ITEM = '[data-motion]';
/** Value of `trigger` before the first animation. */
const NOT_ANIMATED = Symbol('not animated');

/**
 * Enter animation of a view: on the first render with content and after
 * every change of `trigger` (e.g. a route parameter of a reused component),
 * the host's elements marked with `data-motion` fade in and slide up one
 * after another. Skipped when the user prefers reduced motion.
 * Call in an injection context.
 */
export function injectEnterAnimation(trigger: () => unknown): void {
  const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  let animated: unknown = NOT_ANIMATED;
  let context: ReturnType<typeof prepareReveal> | undefined;

  afterEveryRender(() => {
    const key = trigger();
    if (Object.is(key, animated)) return;
    const items = host.querySelectorAll<HTMLElement>(MOTION_ITEM);
    // Content may come later (e.g. after the translations load).
    if (items.length === 0) {
      return;
    }
    animated = key;
    context?.cancel();
    if (prefersReducedMotion()) {
      return;
    }
    context = prepareReveal([...items]);
    context.play();
  });

  inject(DestroyRef).onDestroy(() => context?.cancel());
}
