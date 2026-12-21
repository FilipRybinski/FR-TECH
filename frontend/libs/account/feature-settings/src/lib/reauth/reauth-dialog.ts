import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormField, FormRoot, form, validate } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideClock,
  lucideInfo,
  lucideLoaderCircle,
  lucideMail,
  lucideShieldCheck,
  lucideTriangleAlert,
  lucideWifiOff,
  lucideX,
} from '@ng-icons/lucide';
import {
  ACCOUNT_RULES,
  AccountApi,
  accountQueryOptions,
  compactCode,
  isAppCode,
  isRecoveryCode,
} from '@fr-tech/account/data-access';
import { AuthStore } from '@fr-tech/auth/data-access';
import { AdminContact } from '@fr-tech/shared/ui';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardDialogImports } from '@zard/components/dialog';
import { ZardInputComponent } from '@zard/components/input';
import { ZardSkeletonComponent } from '@zard/components/skeleton';

import { SettingsActions } from '../actions/settings-actions';
import { ReauthFlow, type ReauthView } from './reauth-flow';

/** Panel classes: a bottom sheet on a phone, a card from `sm`; c5n is 440 px wide like the mockup dialog. */
const PANEL =
  'max-h-[calc(100dvh-1rem)] overflow-y-auto motion-reduce:transition-none! max-sm:top-auto max-sm:bottom-0 max-sm:left-0 max-sm:max-w-full max-sm:translate-x-0 max-sm:translate-y-0 max-sm:transform-none max-sm:rounded-t-3xl max-sm:rounded-b-none max-sm:px-4 max-sm:pt-6 max-sm:pb-[calc(1.5rem+env(safe-area-inset-bottom))] max-sm:duration-[240ms] max-sm:ease-[cubic-bezier(0.2,0,0,1)] max-sm:data-[state=closed]:translate-y-6 max-sm:data-[state=closed]:transform-none sm:rounded-3xl sm:p-6 motion-reduce:starting:transform-none! motion-reduce:starting:opacity-100! max-sm:starting:translate-y-6 max-sm:motion-reduce:starting:translate-y-0!';
const initial = { password: '', code: '', recovery: '' };

/**
 * "Potwierdź, że to Ty" (mockup group C, screens c1–c13b): one window for every sensitive action. The state and the
 * calls are in `ReauthFlow`; this component is the window, its fields and its texts.
 */
@Component({
  selector: 'app-reauth-dialog',
  imports: [
    AdminContact,
    FormField,
    FormRoot,
    NgIcon,
    NgTemplateOutlet,
    TranslocoDirective,
    ZardButtonComponent,
    ZardDialogImports,
    ZardInputComponent,
    ZardSkeletonComponent,
  ],
  viewProviders: [
    provideIcons({
      lucideClock,
      lucideInfo,
      lucideLoaderCircle,
      lucideMail,
      lucideShieldCheck,
      lucideTriangleAlert,
      lucideWifiOff,
      lucideX,
    }),
  ],
  templateUrl: './reauth-dialog.html',
})
export class ReauthDialog {
  protected readonly flow = inject(ReauthFlow);
  protected readonly actions = inject(SettingsActions);
  private readonly accountApi = inject(AccountApi);
  private readonly auth = inject(AuthStore);
  /** The address of "Napisz do administratora"; null (nothing configured) shows the note instead of the link. */
  protected readonly adminEmail = signal<string | null>(null);
  private readonly account = injectQuery(() =>
    accountQueryOptions(this.accountApi),
  );

  protected readonly fields = signal(initial);
  protected readonly form = form(
    this.fields,
    (path) => {
      validate(path.password, ({ value }) =>
        this.flow.view() === 'password' &&
        (!value() || value().length > ACCOUNT_RULES.currentPasswordMax)
          ? { kind: 'password' }
          : undefined,
      );
      validate(path.code, ({ value }) =>
        (this.flow.view() === 'emailCode' || this.flow.view() === 'appCode') &&
        !isAppCode(value())
          ? { kind: 'code' }
          : undefined,
      );
      validate(path.recovery, ({ value }) =>
        this.flow.view() === 'recovery' && !isRecoveryCode(value())
          ? { kind: 'recovery' }
          : undefined,
      );
    },
    { submission: { action: () => this.submit() } },
  );

  /** a***@example.com: the address is shown masked in the window (mockup MASK). */
  protected readonly masked = computed(() => {
    const email = this.account.data()?.email;
    if (!email?.includes('@')) return '';
    const [name, domain] = email.split('@');
    return `${name.charAt(0)}***@${domain}`;
  });

  /** The Google way exists only where Google is connected, and never for disconnecting Google itself. */
  protected readonly googleOffered = computed(
    () => this.flow.googleLinked() && this.flow.context() !== 'dis',
  );
  protected readonly googleDisabled = computed(
    () => this.flow.googleLinked() && this.flow.context() === 'dis',
  );

  protected readonly panelClass = computed(() =>
    this.flow.view() === 'noCodes' ? `${PANEL} sm:max-w-[440px]` : PANEL,
  );

  protected readonly second = computed(() => {
    const view = this.flow.view();
    return view === 'appCode' || view === 'recovery' || view === 'noCodes';
  });
  protected readonly expiredHead = computed(
    () =>
      this.flow.expired() &&
      (this.flow.view() === 'password' || this.flow.view() === 'methods'),
  );
  protected readonly attemptsKey = computed(() =>
    this.flow.attemptsLeft() === 1
      ? 'settings.reauth.attemptsOne'
      : this.flow.attemptsLeft() === 0
        ? 'settings.reauth.attemptsNone'
        : 'settings.reauth.attemptsMany',
  );

  constructor() {
    void this.auth
      .adminContact()
      .then((email) => this.adminEmail.set(email))
      .catch(() => undefined);
    effect(() => {
      // Every screen starts with empty fields; the first field gets the focus.
      this.flow.view();
      this.form().reset(initial);
      setTimeout(() =>
        document
          .querySelector<HTMLElement>('[data-reauth-focus]')
          ?.focus({ preventScroll: true }),
      );
    });
  }

  protected visibility(visible: boolean): void {
    if (!visible && !this.flow.busy()) this.flow.cancel();
  }

  protected timer(seconds: number): string {
    return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
  }

  protected choose(view: ReauthView): void {
    this.flow.goTo(view);
  }

  protected google(): void {
    this.flow.startGoogle((url) => location.assign(url));
  }

  /** c5n: the way out of an account without a phone and codes is the delayed switch-off (A14); nothing is changed here. */
  protected askToSwitchOff(): void {
    const email = this.account.data()?.email;
    this.flow.cancel();
    if (email) void this.actions.sendDisableLink(email);
  }

  protected retry(): void {
    this.flow.unlock();
  }

  private async submit(): Promise<void> {
    const { password, code, recovery } = this.fields();
    switch (this.flow.view()) {
      case 'password':
        return this.flow.submitPassword(password);
      case 'emailCode':
        return this.flow.submitEmailCode(compactCode(code));
      case 'appCode':
        return this.flow.submitApp(compactCode(code));
      case 'recovery':
        return this.flow.submitRecovery(compactCode(recovery));
      default:
        return undefined;
    }
  }
}
