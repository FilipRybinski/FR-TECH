import { Component, inject } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { accountQueryOptions } from '@fr-tech/account/data-access';
import { SkeletonPage } from '@fr-tech/shared/ui';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { SettingsActions } from './settings-actions';

@Component({
  selector: 'app-account-page',
  imports: [SkeletonPage, TranslocoDirective, ZardButtonComponent],
  templateUrl: './account-page.html',
  host: { class: 'flex flex-col gap-5' },
})
export class AccountPage {
  protected readonly actions = inject(SettingsActions);
  protected readonly account = injectQuery(() =>
    accountQueryOptions(this.actions.api),
  );
}
