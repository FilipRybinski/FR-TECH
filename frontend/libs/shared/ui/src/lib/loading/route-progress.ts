import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  NavigationCancel,
  NavigationEnd,
  NavigationError,
  NavigationStart,
  Router,
} from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';

/** Navigations shorter than this never show the bar (no flash on fast clicks). */
export const ROUTE_PROGRESS_DELAY_MS = 150;

/**
 * Thin bar at the top of the window while a navigation waits (lazy code,
 * guards, feature flags), like in most web apps. Placed once in the app root.
 */
@Component({
  selector: 'app-route-progress',
  imports: [TranslocoDirective],
  template: `
    @if (visible()) {
      <div
        *transloco="let t"
        role="progressbar"
        class="h-full overflow-hidden bg-primary/15"
        [attr.aria-label]="t('loading.page')"
      >
        <div class="route-progress-bar h-full w-2/5 bg-primary"></div>
      </div>
    }
  `,
  host: {
    class: 'pointer-events-none fixed inset-x-0 top-0 z-[100] block h-[3px]',
  },
})
export class RouteProgress {
  protected readonly visible = signal(false);

  constructor() {
    let timer: ReturnType<typeof setTimeout> | undefined;
    const stop = () => {
      clearTimeout(timer);
      timer = undefined;
    };
    inject(Router)
      .events.pipe(takeUntilDestroyed())
      .subscribe((event) => {
        if (event instanceof NavigationStart) {
          stop();
          timer = setTimeout(
            () => this.visible.set(true),
            ROUTE_PROGRESS_DELAY_MS,
          );
        } else if (
          event instanceof NavigationEnd ||
          event instanceof NavigationCancel ||
          event instanceof NavigationError
        ) {
          stop();
          this.visible.set(false);
        }
      });
    inject(DestroyRef).onDestroy(stop);
  }
}
