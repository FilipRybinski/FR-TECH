import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowRight,
  lucideCheck,
  lucideLayoutGrid,
  lucideUsers,
} from '@ng-icons/lucide';
import { injectScrollReveal } from '@fr-tech/shared/ui/motion';
import { Footer, PublicNavbar } from '@fr-tech/shared/ui-layout';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, type NavLink } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import type { LandingKey } from '../landing-keys';

interface Step {
  n: number;
  title: LandingKey;
  text: LandingKey;
}

@Component({
  selector: 'app-landing-page',
  imports: [
    RouterLink,
    TranslocoDirective,
    NgIcon,
    PublicNavbar,
    Footer,
    ZardButtonComponent,
  ],
  viewProviders: [
    provideIcons({
      lucideArrowRight,
      lucideCheck,
      lucideLayoutGrid,
      lucideUsers,
    }),
  ],
  templateUrl: './landing-page.html',
  host: { class: 'flex min-h-dvh flex-col bg-background text-foreground' },
})
export class LandingPage {
  protected readonly navLinks: readonly NavLink<CommonKey>[] = [
    { labelKey: 'nav.start', link: APP_PATHS.home, current: true },
    { labelKey: 'nav.modules', link: APP_PATHS.home, fragment: 'modules' },
    {
      labelKey: 'nav.howItWorks',
      link: APP_PATHS.home,
      fragment: 'how-it-works',
    },
    { labelKey: 'nav.cv', link: APP_PATHS.cv },
  ];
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
  protected readonly paths = APP_PATHS;

  constructor() {
    // Sections fade in when scrolled (or linked) into view.
    injectScrollReveal();
  }

  protected readonly perks: readonly LandingKey[] = [
    'landing.hero.perks.free',
    'landing.hero.perks.browser',
    'landing.hero.perks.noInstall',
  ];
  protected readonly steps: readonly Step[] = [
    { n: 1, title: 'landing.how.step1.title', text: 'landing.how.step1.text' },
    { n: 2, title: 'landing.how.step2.title', text: 'landing.how.step2.text' },
    { n: 3, title: 'landing.how.step3.title', text: 'landing.how.step3.text' },
  ];
}
