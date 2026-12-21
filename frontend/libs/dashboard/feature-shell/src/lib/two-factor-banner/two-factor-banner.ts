import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideTriangleAlert } from '@ng-icons/lucide';
import {
  AccountApi,
  accountQueryKeys,
  twoFactorDisableQueryOptions,
} from '@fr-tech/account/data-access';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { LocalDatePipe } from '@fr-tech/shared/util-i18n';

/**
 * Mockup D8: while a request to turn off two-step verification waits, every signed-in session shows
 * the deadline and a way to cancel it (the request could come from someone who got into the mailbox).
 */
@Component({
  selector: 'app-two-factor-banner',
  imports: [
    LocalDatePipe,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
  ],
  viewProviders: [provideIcons({ lucideTriangleAlert })],
  templateUrl: './two-factor-banner.html',
  host: { class: 'contents' },
})
export class TwoFactorBanner {
  private readonly api = inject(AccountApi);
  private readonly cache = inject(QueryClient);
  protected readonly request = injectQuery(() =>
    twoFactorDisableQueryOptions(this.api),
  );
  protected readonly cancelling = signal<boolean>(false);
  protected readonly securityPath = APP_PATHS.settingsSecurity;

  protected async cancel(): Promise<void> {
    if (this.cancelling()) return;
    this.cancelling.set(true);
    try {
      await this.api.cancelTwoFactorDisable();
      await Promise.all([
        this.cache.invalidateQueries({
          queryKey: accountQueryKeys.twoFactorDisable(),
        }),
        this.cache.invalidateQueries({ queryKey: accountQueryKeys.account() }),
      ]);
    } catch {
      // The error interceptor already showed the failure; the banner stays so the user can retry.
    } finally {
      this.cancelling.set(false);
    }
  }
}
