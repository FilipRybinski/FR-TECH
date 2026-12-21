import { Component, computed, inject } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  accountQueryKeys,
  trustedBrowsersQueryOptions,
} from '@fr-tech/account/data-access';
import { SkeletonList } from '@fr-tech/shared/ui';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { SettingsActions } from '../actions/settings-actions';
import { LocalDatePipe } from '@fr-tech/shared/util-i18n';

/**
 * Settings → Bezpieczeństwo: browsers that skip the second step at sign-in (mockup D9). They also
 * shorten the wait when turning two-step verification off (72 h instead of 14 days).
 */
@Component({
  selector: 'app-trusted-browsers',
  imports: [
    LocalDatePipe,
    SkeletonList,
    TranslocoDirective,
    ZardButtonComponent,
  ],
  templateUrl: './trusted-browsers.html',
  host: { class: 'contents' },
})
export class TrustedBrowsers {
  protected readonly actions = inject(SettingsActions);
  private readonly cache = inject(QueryClient);
  protected readonly browsers = injectQuery(() =>
    trustedBrowsersQueryOptions(this.actions.api),
  );
  protected readonly count = computed(() => this.browsers.data()?.length ?? 0);

  protected async remove(id: string): Promise<void> {
    const result = await this.actions.run(
      () => this.actions.api.removeTrustedBrowser(id),
      'trusted',
    );
    if (result) await this.reload();
  }

  protected async removeAll(): Promise<void> {
    const result = await this.actions.run(
      () => this.actions.api.removeAllTrustedBrowsers(),
      'trusted',
    );
    if (result) await this.reload();
  }

  private async reload(): Promise<void> {
    await this.cache.invalidateQueries({
      queryKey: accountQueryKeys.trustedBrowsers(),
    });
  }
}
