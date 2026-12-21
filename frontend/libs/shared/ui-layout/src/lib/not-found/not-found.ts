import { Component, DestroyRef, inject } from '@angular/core';
import { Meta } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, type NavLink } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import { Footer } from '../footer/footer';
import { PublicNavbar } from '../navbar/public-navbar';

/**
 * "Nie ma takiej strony": what an unknown address shows (the address stays in the bar, the server answers 200).
 * Also what a page the user may not open looks like (an admin address for an ordinary account, a module that is
 * switched off), so nothing tells it apart from an address that never existed. Kept out of search results.
 */
@Component({
  selector: 'app-not-found-content',
  imports: [RouterLink, TranslocoDirective, ZardButtonComponent],
  host: { class: 'block' },
  template: `
    <section
      *transloco="let t"
      class="mx-auto flex max-w-[560px] flex-col items-center gap-4 px-4 py-16 text-center"
    >
      <p
        class="m-0 text-[0.8125rem] font-semibold text-brand"
        aria-hidden="true"
      >
        404
      </p>
      <h1 class="m-0 text-[2rem] leading-tight font-bold tracking-[-0.03em]">
        {{ t('notFound.title') }}
      </h1>
      <p class="m-0 text-base leading-relaxed text-muted-foreground">
        {{ t('notFound.text') }}
      </p>
      <a
        z-button
        [routerLink]="home"
        class="mt-2 h-12 rounded-[10px] px-[22px]"
        >{{ t('notFound.back') }}</a
      >
    </section>
  `,
})
export class NotFoundContent {
  protected readonly home = APP_PATHS.home;

  constructor() {
    const meta = inject(Meta);
    meta.updateTag({ name: 'robots', content: 'noindex' });
    inject(DestroyRef).onDestroy(() => meta.removeTag('name="robots"'));
  }
}

/** <see cref="NotFoundContent"/> in the public layout (outside the panel). */
@Component({
  selector: 'app-not-found-page',
  imports: [NotFoundContent, PublicNavbar, Footer],
  host: { class: 'flex min-h-dvh flex-col bg-background text-foreground' },
  template: `
    <div class="px-4 pt-4 sm:px-6">
      <app-public-navbar
        [links]="navLinks"
        [secondaryAction]="login"
        [primaryAction]="register"
      />
    </div>
    <main id="main" tabindex="-1" class="flex-1">
      <app-not-found-content />
    </main>
    <app-footer [links]="footerLinks" />
  `,
})
export class NotFoundPage {
  protected readonly navLinks: readonly NavLink<CommonKey>[] = [
    { labelKey: 'nav.start', link: APP_PATHS.home },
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
    { labelKey: 'nav.cv', link: APP_PATHS.cv },
  ];
}
