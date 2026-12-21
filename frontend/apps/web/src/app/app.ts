import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { PreferencesStore } from '@fr-tech/shared/state';
import { RouteProgress, SnackbarHost } from '@fr-tech/shared/ui';
import { CookieBanner, SkipLink } from '@fr-tech/shared/ui-layout';
import { ZardSonnerComponent } from '@zard/components/sonner';

@Component({
  selector: 'app-root',
  imports: [
    RouteProgress,
    RouterOutlet,
    SnackbarHost,
    ZardSonnerComponent,
    CookieBanner,
    SkipLink,
  ],
  template: `
    <!-- First element of every page: jumps into <main id="main">. -->
    <app-skip-link />
    <!-- Thin bar at the top while a navigation waits for code or guards. -->
    <app-route-progress />
    <router-outlet />
    <!-- Results of backend requests (SPEC § 4.10). -->
    <app-snackbar-host />
    <!-- Local messages with an action (new version, form thanks). -->
    <z-sonner [theme]="preferences.resolvedTheme()" position="bottom-center" />
    <!-- Cookie consent until the visitor decides (policy on /terms#cookies). -->
    <app-cookie-banner />
  `,
})
export class App {
  protected readonly preferences = inject(PreferencesStore);
}
