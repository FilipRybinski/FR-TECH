import { Component, input, model } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideLock, lucideMail } from '@ng-icons/lucide';

export type LoginMethod = 'password' | 'code' | 'google';

/**
 * "Hasło / Kod z e-maila / Google": the three ways to sign in as a group of
 * toggle buttons (design V3). Google is left out when it is not configured.
 */
@Component({
  selector: 'app-login-method-switch',
  imports: [TranslocoDirective, NgIcon],
  viewProviders: [provideIcons({ lucideLock, lucideMail })],
  host: { class: 'block' },
  template: `
    <div
      *transloco="let t"
      role="group"
      [attr.aria-label]="t('auth.login.methods.label')"
      class="grid gap-2"
      [class]="googleAvailable() ? 'grid-cols-3' : 'grid-cols-2'"
    >
      <button
        type="button"
        data-testid="method-password"
        [class]="buttonClass('password')"
        [attr.aria-pressed]="method() === 'password'"
        (click)="method.set('password')"
      >
        <ng-icon name="lucideLock" size="20" aria-hidden="true" />
        {{ t('auth.login.methods.password') }}
      </button>
      <button
        type="button"
        data-testid="method-code"
        [class]="buttonClass('code')"
        [attr.aria-pressed]="method() === 'code'"
        (click)="method.set('code')"
      >
        <ng-icon name="lucideMail" size="20" aria-hidden="true" />
        {{ t('auth.login.methods.code') }}
      </button>
      @if (googleAvailable()) {
        <button
          type="button"
          data-testid="method-google"
          [class]="buttonClass('google')"
          [attr.aria-pressed]="method() === 'google'"
          (click)="method.set('google')"
        >
          <img src="/icons/google.svg" alt="" width="20" height="20" />
          {{ t('auth.login.methods.google') }}
        </button>
      }
    </div>
  `,
})
export class LoginMethodSwitch {
  readonly method = model.required<LoginMethod>();
  readonly googleAvailable = input(false);

  protected buttonClass(method: LoginMethod): string {
    const base =
      'flex min-h-[72px] min-w-0 flex-col items-center justify-center gap-1.5 rounded-[10px] border px-1 text-[0.8125rem] font-semibold outline-none focus-visible:ring-3 focus-visible:ring-ring/50';
    return this.method() === method
      ? `${base} border-transparent bg-accent text-accent-foreground ring-2 ring-brand ring-inset`
      : `${base} border-border bg-background text-foreground hover:bg-accent`;
  }
}
