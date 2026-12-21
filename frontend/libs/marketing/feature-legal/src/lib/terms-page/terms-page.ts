import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCookie, lucideFileText } from '@ng-icons/lucide';
import { CookieConsentStore } from '@fr-tech/shared/state';
import { Footer, PublicNavbar } from '@fr-tech/shared/ui-layout';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, type NavLink } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import { STORAGE_ROWS, TERMS_SECTIONS } from '../legal-content';
import { LEGAL_CONFIG } from '../legal-config';

/**
 * /terms: Regulamin with the privacy (#privacy) and cookie policy (#cookies)
 * sections, in the public layout (dotted header, pill navbar, footer).
 * Contents on the left on desktop; the cookie section lists every cookie and
 * storage key and reopens the cookie banner settings.
 */
@Component({
  selector: 'app-terms-page',
  imports: [
    RouterLink,
    TranslocoDirective,
    NgIcon,
    PublicNavbar,
    Footer,
    ZardButtonComponent,
  ],
  viewProviders: [provideIcons({ lucideCookie, lucideFileText })],
  templateUrl: './terms-page.html',
  host: { class: 'flex min-h-dvh flex-col bg-background text-foreground' },
})
export class TermsPage {
  protected readonly consent = inject(CookieConsentStore);

  protected readonly sections = TERMS_SECTIONS;
  protected readonly rows = STORAGE_ROWS;
  /** Interpolated into every paragraph ({{ operator }}, {{ email }}...). */
  protected readonly params = LEGAL_CONFIG;
  protected readonly termsPath = APP_PATHS.terms;

  protected readonly navLinks: readonly NavLink<CommonKey>[] = [
    { labelKey: 'nav.start', link: APP_PATHS.home },
    { labelKey: 'nav.modules', link: APP_PATHS.home, fragment: 'modules' },
    { labelKey: 'nav.cv', link: APP_PATHS.cv },
  ];
  /** As on the landing page; signed in, the navbar shows "Pulpit" instead. */
  protected readonly login: NavLink<CommonKey> = {
    labelKey: 'nav.login',
    link: APP_PATHS.login,
  };
  protected readonly register: NavLink<CommonKey> = {
    labelKey: 'nav.register',
    link: APP_PATHS.register,
  };
  protected readonly footerLinks: readonly NavLink<CommonKey>[] = [
    { labelKey: 'nav.modules', link: APP_PATHS.home, fragment: 'modules' },
    { labelKey: 'nav.cv', link: APP_PATHS.cv },
    { labelKey: 'nav.contact', link: APP_PATHS.cv, fragment: 'contact' },
  ];
}
