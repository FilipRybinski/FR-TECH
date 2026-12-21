import { DatePipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMail } from '@ng-icons/lucide';
import { AccountApi, accountQueryOptions } from '@fr-tech/account/data-access';
import { SkeletonPage } from '@fr-tech/shared/ui';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { SettingsActions } from '../actions/settings-actions';

/**
 * Settings → Profil (D-U2): the e-mail address is the only identity of the
 * account, so this page shows just that (and starts the change of it).
 */
@Component({
  selector: 'app-profile-page',
  imports: [
    DatePipe,
    TranslocoDirective,
    NgIcon,
    SkeletonPage,
    ZardButtonComponent,
  ],
  viewProviders: [provideIcons({ lucideMail })],
  templateUrl: './profile-page.html',
  host: { class: 'flex flex-col gap-5' },
})
export class ProfilePage {
  protected readonly actions = inject(SettingsActions);
  private readonly api = inject(AccountApi);

  protected readonly account = injectQuery(() => accountQueryOptions(this.api));
}
