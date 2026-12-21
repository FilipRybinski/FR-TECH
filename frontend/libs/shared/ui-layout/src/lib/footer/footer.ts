import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { CookieConsentStore } from '@fr-tech/shared/state';
import { Logo } from '@fr-tech/shared/ui';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, type NavLink } from '@fr-tech/shared/util-models';

import { VISITOR, visibleLinks } from '../session/visitor';

/**
 * Page footer on the soft background: logo with tagline, links, copyright,
 * and always the legal links: Regulamin and the cookie settings (banner).
 * With the panel on, links to the landing page are hidden (it redirects to the dashboard).
 */
@Component({
  selector: 'app-footer',
  imports: [RouterLink, TranslocoDirective, Logo],
  host: { class: 'mt-auto block border-t border-border bg-soft' },
  template: `
    <footer
      *transloco="let t"
      class="mx-auto flex max-w-[1160px] flex-wrap items-center justify-between gap-4 px-6 py-7"
    >
      <span class="flex items-center gap-2">
        <app-logo [size]="22" />
        <span class="ms-2 text-[0.8125rem] text-muted-foreground">{{
          t('brand.tagline')
        }}</span>
      </span>
      @if (visibleLinks().length) {
        <nav
          [attr.aria-label]="t('nav.footerLabel')"
          class="flex flex-wrap gap-1"
        >
          @for (item of visibleLinks(); track item.labelKey) {
            <a
              [routerLink]="item.link"
              [fragment]="item.fragment"
              class="inline-flex min-h-10 items-center rounded-lg px-3.5 font-medium text-muted-foreground hover:bg-accent hover:text-foreground"
              >{{ t(item.labelKey) }}</a
            >
          }
        </nav>
      }
      <div
        class="flex flex-wrap items-center gap-x-1 gap-y-1 text-[0.8125rem] text-muted-foreground"
      >
        <span class="me-2">{{ t('brand.copyright', { year }) }}</span>
        <nav
          [attr.aria-label]="t('nav.legalLabel')"
          class="flex flex-wrap items-center gap-1"
        >
          <a
            [routerLink]="termsPath"
            data-testid="footer-terms"
            [class]="legalLinkClass"
            >{{ t('nav.terms') }}</a
          >
          <button
            type="button"
            data-testid="footer-cookie-settings"
            [class]="legalLinkClass"
            (click)="consent.openSettings()"
          >
            {{ t('nav.cookieSettings') }}
          </button>
        </nav>
      </div>
    </footer>
  `,
})
export class Footer {
  readonly links = input<readonly NavLink<CommonKey>[]>([]);
  private readonly visitor = inject(VISITOR);
  protected readonly visibleLinks = computed(() =>
    visibleLinks(this.links(), this.visitor()),
  );
  protected readonly year: number = new Date().getFullYear();
  protected readonly consent = inject(CookieConsentStore);
  protected readonly termsPath = APP_PATHS.terms;
  protected readonly legalLinkClass =
    'inline-flex min-h-10 cursor-pointer items-center rounded-lg px-2.5 font-medium text-muted-foreground hover:bg-accent hover:text-foreground';
}
