import { DOCUMENT, ViewportScroller } from '@angular/common';
import { inject, Service } from '@angular/core';

import { MOTION, prefersReducedMotion } from './motion-settings';

/**
 * The router's scroller with Motion: links with a fragment (routerLink +
 * fragment, e.g. /#modules) scroll smoothly to the anchor instead of jumping.
 * The target's CSS scroll-margin-top (Tailwind scroll-mt-*) is kept as the
 * offset. Positions (back/forward, new page) are restored instantly.
 * Motion is loaded on the first anchor scroll (dynamic import), so it is not
 * part of the app's initial bundle.
 */
@Service({ autoProvided: false })
export class MotionViewportScroller extends ViewportScroller {
  private readonly document = inject(DOCUMENT);
  private offset: () => [number, number] = () => [0, 0];
  private pending?: AbortController;

  setOffset(offset: [number, number] | (() => [number, number])): void {
    this.offset = typeof offset === 'function' ? offset : () => offset;
  }

  getScrollPosition(): [number, number] {
    const view = this.document.defaultView;
    return view ? [view.scrollX, view.scrollY] : [0, 0];
  }

  scrollToPosition(position: [number, number], options?: ScrollOptions): void {
    this.pending?.abort();
    this.document.defaultView?.scrollTo({
      ...options,
      left: position[0],
      top: position[1],
    });
  }

  scrollToAnchor(anchor: string, options?: ScrollOptions): void {
    this.pending?.abort();
    const target = this.findAnchor(anchor);
    const view = this.document.defaultView;
    if (!target || !view) {
      return;
    }
    const margin = parseFloat(view.getComputedStyle(target).scrollMarginTop);
    const offsetY = this.offset()[1] + (Number.isNaN(margin) ? 0 : margin);

    const jump = () => {
      const top = target.getBoundingClientRect().top + view.scrollY - offsetY;
      view.scrollTo({ left: view.scrollX, top });
    };
    if (prefersReducedMotion() || options?.behavior === 'instant') {
      jump();
      return;
    }
    const pending = (this.pending = new AbortController());
    const { signal } = pending;
    const stop = () => pending.abort();
    for (const event of ['wheel', 'touchstart', 'pointerdown', 'keydown']) {
      view.addEventListener(event, stop, { signal, passive: true });
    }
    import('motion').then(
      ({ animate }) => {
        if (signal.aborted || !target.isConnected) return;
        const end = target.getBoundingClientRect().top + view.scrollY - offsetY;
        const controls = animate(view.scrollY, end, {
          duration: MOTION.scrollDuration,
          ease: MOTION.scrollEase,
          onUpdate(top) {
            view.scrollTo({ left: view.scrollX, top, behavior: 'instant' });
          },
          onComplete: stop,
        });
        signal.addEventListener('abort', () => controls.stop(), { once: true });
      },
      () => {
        if (!signal.aborted) {
          stop();
          jump();
        }
      },
    );
  }
  setHistoryScrollRestoration(scrollRestoration: 'auto' | 'manual'): void {
    const history = this.document.defaultView?.history;
    if (history) {
      history.scrollRestoration = scrollRestoration;
    }
  }

  /** Element with the anchor as id, else the first one with it as name. */
  private findAnchor(anchor: string): HTMLElement | null {
    return (
      this.document.getElementById(anchor) ??
      this.document.getElementsByName(anchor).item(0)
    );
  }
}
