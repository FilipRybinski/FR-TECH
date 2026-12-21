import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import {
  CENTER_LINK_CLASS,
  HEADING_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { AuthAlert } from '../shared/auth-alert';

/**
 * M1 A10: an invalid, expired or already used password reset link.
 */
@Component({
  selector: 'app-link-expired',
  imports: [AuthAlert, RouterLink, TranslocoDirective, ZardButtonComponent],
  template: `
    <ng-container *transloco="let t">
      <h1 [class]="headingClass">{{ t('auth.expired.reset.heading') }}</h1>
      <app-auth-alert tone="info">{{
        t('auth.expired.reset.lead')
      }}</app-auth-alert>
      <a z-button [routerLink]="forgotPath" [class]="submitClass">{{
        t('auth.expired.submit')
      }}</a>
      <a [routerLink]="loginPath" [class]="centerLinkClass">{{
        t('auth.layout.footerBack')
      }}</a>
    </ng-container>
  `,
  host: { class: 'contents' },
})
export class LinkExpired {
  protected readonly forgotPath = APP_PATHS.forgotPassword;
  protected readonly loginPath = APP_PATHS.login;
  protected readonly headingClass = HEADING_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly centerLinkClass = CENTER_LINK_CLASS;
}
