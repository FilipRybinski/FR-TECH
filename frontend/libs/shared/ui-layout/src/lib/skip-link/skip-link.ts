import { DOCUMENT } from '@angular/common';
import { Component, inject } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';

/** Id of the content area every layout marks with `<main id="main" tabindex="-1">`. */
const MAIN_ID = 'main';

/**
 * "Przejdź do treści": the first element of every page (invisible until it gets the keyboard focus). It moves the
 * focus into `<main>` itself (not only the scroll position) and leaves the address alone.
 */
@Component({
  selector: 'app-skip-link',
  imports: [TranslocoDirective],
  host: { class: 'contents' },
  template: `
    <a
      *transloco="let t"
      href="#main"
      data-testid="skip-link"
      class="sr-only focus:not-sr-only focus:fixed focus:start-3 focus:top-3 focus:z-[100] focus:inline-flex focus:min-h-11 focus:items-center focus:rounded-[10px] focus:bg-primary focus:px-4 focus:font-semibold focus:text-primary-foreground focus:shadow-dropdown focus:ring-3 focus:ring-ring focus:outline-none"
      (click)="jump($event)"
      >{{ t('nav.skipToContent') }}</a
    >
  `,
})
export class SkipLink {
  private readonly document = inject(DOCUMENT);

  protected jump(event: Event): void {
    const main = this.document.getElementById(MAIN_ID);
    if (!main) {
      return;
    }
    event.preventDefault();
    main.focus({ preventScroll: false });
  }
}
