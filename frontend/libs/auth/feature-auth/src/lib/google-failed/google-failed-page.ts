import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMail } from '@ng-icons/lucide';
import { APP_PATHS } from '@fr-tech/shared/util-models';

import { HEADING_CLASS, PROVIDER_CLASS, SUBMIT_CLASS } from '../field-classes';
import { AuthAlert } from '../shared/auth-alert';
import { AuthLayout } from '../shared/auth-layout';
import { keepOutOfSearch } from '../shared/noindex';

/**
 * `/google-failed` (mockup b9): where the backend sends a Google sign-in that did not work (the address was not
 * verified, the answer was wrong). The text is the same for every cause, so it does not reveal whether an account exists.
 */
@Component({
  selector: 'app-google-failed-page',
  imports: [RouterLink, TranslocoDirective, NgIcon, AuthAlert, AuthLayout],
  viewProviders: [provideIcons({ lucideMail })],
  template: `
    <app-auth-layout *transloco="let t" intro="google">
      <!-- Mockup b9: heading, alert and actions are one 16 px column (the layout's own gap is 22 px). -->
      <div class="flex flex-col gap-4">
        <h1 [class]="headingClass">{{ t('auth.googleFailed.title') }}</h1>
        <app-auth-alert tone="err" data-testid="google-failed">
          {{ t('auth.googleFailed.text') }}
        </app-auth-alert>
        <div class="flex flex-col gap-2">
          <a
            data-testid="google-failed-retry"
            [href]="googleStartUrl"
            [class]="providerClass"
          >
            <img src="/icons/google.svg" alt="" width="18" height="18" />
            {{ t('auth.googleFailed.retry') }}
          </a>
          <a
            data-testid="google-failed-code"
            [routerLink]="loginPath"
            [queryParams]="{ method: 'code' }"
            [class]="codeLinkClass"
          >
            <ng-icon name="lucideMail" size="18" aria-hidden="true" />
            {{ t('auth.googleFailed.code') }}
          </a>
        </div>
      </div>
    </app-auth-layout>
  `,
  host: { class: 'contents' },
})
export class GoogleFailedPage {
  constructor() {
    keepOutOfSearch();
  }

  protected readonly googleStartUrl = '/Identity/Google/Start';
  protected readonly loginPath = APP_PATHS.login;
  protected readonly headingClass = HEADING_CLASS;
  protected readonly providerClass = PROVIDER_CLASS.replace(
    'mt-[22px]',
    'mt-0',
  );
  /** A link (not a `z-button`, which would give it the role "button"), drawn like an outline button with a visible focus outline. */
  protected readonly codeLinkClass =
    SUBMIT_CLASS +
    ' inline-flex items-center justify-center gap-2 border border-border bg-background hover:bg-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring dark:border-input dark:bg-input/30';
}
