import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { AccountApi } from '@myapp/account/data-access';
import { SnackbarStore } from '@myapp/shared/state';
import { toApiError } from '@myapp/shared/util-config';
import type { ReauthResult } from '@myapp/shared/util-api-contracts/identity/types';

/** The windows of "Potwierdź, że to Ty" (mockup CTX); `trusted` is the removal of a trusted browser. */
export type ReauthContext = 'email' | 'del' | 'dis' | 'link' | 'trusted';

const REAUTH_CONTEXTS: readonly ReauthContext[] = [
  'email',
  'del',
  'dis',
  'link',
  'trusted',
];

export function isReauthContext(value: unknown): value is ReauthContext {
  return REAUTH_CONTEXTS.some((context) => context === value);
}

/** Screens of the dialog: c1 password, c2 choice, c3 e-mail code, c4 app code, c5 recovery code, c5n no way out, c8 lock. */
export type ReauthView =
  | 'loading'
  | 'password'
  | 'methods'
  | 'emailCode'
  | 'appCode'
  | 'recovery'
  | 'noCodes'
  | 'google'
  | 'googleWrong'
  | 'locked';

/** What went wrong with the last answer (the dialog shows the message of the screen). */
type ReauthProblem =
  'password' | 'emailCode' | 'appCode' | 'recovery' | 'network' | 'failed';

/** Backend codes of an action that needs a confirmation it does not have. */
const NEEDS_CONFIRMATION = new Set(['REAUTH_REQUIRED', 'REAUTH_EXPIRED']);

/**
 * "Potwierdź, że to Ty" (docs/ARCHITECTURE.md § 3.2): the state of the dialog and its calls. `require()` opens it and
 * resolves `true` when the person confirmed (at once when a confirmation of the last 10 minutes exists), `false` when
 * the window was closed. The proof itself is an HttpOnly cookie the browser keeps; nothing is stored here.
 */
@Injectable()
export class ReauthFlow {
  private readonly api = inject(AccountApi);
  private readonly snackbar = inject(SnackbarStore);
  private readonly i18n = inject(TranslocoService);

  readonly context = signal<ReauthContext | null>(null);
  readonly view = signal<ReauthView>('loading');
  /** The previous confirmation ran out (c13, c13b). */
  readonly expired = signal(false);
  readonly busy = signal(false);
  readonly problem = signal<ReauthProblem | null>(null);
  readonly attemptsLeft = signal<number | null>(null);
  readonly hasPassword = signal(true);
  readonly googleLinked = signal(false);
  readonly hasRecoveryCodes = signal(true);
  /** Seconds left of the lock (c8) and until another e-mail code may be asked for (c3). */
  readonly lockLeft = signal(0);
  readonly resendLeft = signal(0);

  private resolver: ((confirmed: boolean) => void) | null = null;
  private lockUntil = 0;
  private resendUntil = 0;
  private lastView: ReauthView = 'password';

  constructor() {
    const timer = setInterval(() => {
      const now = Date.now();
      this.lockLeft.set(Math.max(0, Math.ceil((this.lockUntil - now) / 1000)));
      this.resendLeft.set(
        Math.max(0, Math.ceil((this.resendUntil - now) / 1000)),
      );
    }, 1000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer);
      this.finish(false);
    });
  }

  /**
   * Opens the dialog for `context`. `after` says how the person got here: `expired` (c13: the 10 minutes passed),
   * `googleWrong` (c11: Google returned another account), `second` (the first way was done on Google, the app code is next).
   */
  async require(
    context: ReauthContext,
    after?: 'expired' | 'googleWrong' | 'second',
  ): Promise<boolean> {
    if (this.resolver) return false;
    this.context.set(context);
    this.reset(after === 'expired');
    this.view.set('loading');
    let status;
    try {
      status = await this.api.reauthStatus();
    } catch {
      // The dialog opens on the password screen: the first try shows the real problem (c1n).
      this.view.set('password');
      return this.wait();
    }
    if (status.confirmed) {
      this.context.set(null);
      return true;
    }
    this.hasPassword.set(status.hasPassword);
    this.googleLinked.set(status.googleLinked);
    this.hasRecoveryCodes.set(status.hasRecoveryCodes);
    this.expired.set(status.expired || after === 'expired');
    if (after === 'googleWrong') this.view.set('googleWrong');
    else if (status.twoFactor && status.firstStepDone) this.view.set('appCode');
    else this.view.set(status.hasPassword ? 'password' : 'methods');
    return this.wait();
  }

  /**
   * Runs `operation` for an action that needs a confirmation: when the backend answers `REAUTH_REQUIRED` or
   * `REAUTH_EXPIRED` the dialog opens (c13 after 10 minutes) and the operation is repeated once after it.
   */
  async withConfirmation<T>(
    context: ReauthContext,
    operation: () => Promise<T>,
  ): Promise<T> {
    try {
      return await operation();
    } catch (error) {
      const code = needsConfirmation(error);
      if (!code || !(await this.require(context, 'expired'))) throw error;
      return operation();
    }
  }

  submitPassword(password: string): Promise<void> {
    return this.answer(() => this.api.reauthPassword(password), 'password');
  }

  submitEmailCode(code: string): Promise<void> {
    return this.answer(() => this.api.reauthEmailCode(code), 'emailCode');
  }

  submitApp(code: string): Promise<void> {
    return this.answer(() => this.api.reauthTwoFactor({ code }), 'appCode');
  }

  submitRecovery(recoveryCode: string): Promise<void> {
    return this.answer(
      () => this.api.reauthTwoFactor({ recoveryCode }),
      'recovery',
    );
  }

  /** c3: asks for the e-mail code; the screen counts down until another may be asked for. */
  async sendEmailCode(): Promise<void> {
    if (this.busy() || this.resendLeft() > 0) return;
    this.busy.set(true);
    this.problem.set(null);
    try {
      const seconds = await this.api.requestReauthCode();
      this.resendUntil = Date.now() + seconds * 1000;
      this.resendLeft.set(seconds);
      this.view.set('emailCode');
    } catch (error) {
      this.fail(error, 'failed');
    } finally {
      this.busy.set(false);
    }
  }

  /** c10: the Google window; the page leaves and comes back to the settings with `?reauth=`. */
  startGoogle(navigate: (url: string) => void): void {
    const context = this.context();
    this.view.set('google');
    const query = context ? `&ctx=${context}` : '';
    navigate(`/Identity/Google/Start?reauth=true${query}`);
  }

  goTo(view: ReauthView): void {
    this.problem.set(null);
    this.attemptsLeft.set(null);
    this.view.set(view);
  }

  /** From the lock back to where the person was (the button is on after the countdown). */
  unlock(): void {
    this.goTo(this.lastView);
  }

  cancel(): void {
    this.finish(false);
  }

  /** Shown on success: the window closes and the person sees the action again (cact). */
  private confirmed(): void {
    this.snackbar.success(this.i18n.translate('settings.reauth.confirmed'));
    this.finish(true);
  }

  private async answer(
    call: () => Promise<ReauthResult>,
    kind: 'password' | 'emailCode' | 'appCode' | 'recovery',
  ): Promise<void> {
    if (this.busy() || this.lockLeft() > 0) return;
    this.busy.set(true);
    this.problem.set(null);
    this.attemptsLeft.set(null);
    try {
      const result = await call();
      if (result.confirmed) this.confirmed();
      else if (result.secondStepRequired) this.view.set('appCode');
    } catch (error) {
      this.fail(error, kind);
    } finally {
      this.busy.set(false);
    }
  }

  private fail(
    error: unknown,
    kind: 'password' | 'emailCode' | 'appCode' | 'recovery' | 'failed',
  ): void {
    const problem = toApiError(error);
    if (problem.kind === 'tooManyRequests') {
      const seconds = problem.retryAfter ?? 300;
      this.lockUntil = Date.now() + seconds * 1000;
      this.lockLeft.set(seconds);
      this.lastView = this.view() === 'locked' ? this.lastView : this.view();
      this.view.set('locked');
      return;
    }
    if (problem.kind === 'network') {
      this.problem.set('network');
      return;
    }
    if (problem.code === 'REAUTH_FIRST_STEP_REQUIRED') {
      this.view.set(this.hasPassword() ? 'password' : 'methods');
      this.problem.set('failed');
      return;
    }
    const wrong =
      problem.code === 'INVALID_PASSWORD' ||
      problem.code === 'INVALID_SIGN_IN_CODE' ||
      problem.code === 'INVALID_TWO_FACTOR_CODE';
    this.problem.set(wrong ? kind : 'failed');
    const left = attemptsLeftOf(error);
    if (left !== null) this.attemptsLeft.set(left);
  }

  private wait(): Promise<boolean> {
    return new Promise<boolean>((resolve) => {
      this.resolver = resolve;
    });
  }

  private finish(confirmed: boolean): void {
    const resolve = this.resolver;
    this.resolver = null;
    this.context.set(null);
    this.busy.set(false);
    resolve?.(confirmed);
  }

  private reset(expired: boolean): void {
    this.expired.set(expired);
    this.problem.set(null);
    this.attemptsLeft.set(null);
    this.lockUntil = 0;
    this.lockLeft.set(0);
    this.resendUntil = 0;
    this.resendLeft.set(0);
    this.lastView = 'password';
  }
}

/** The code of a 403 that says "confirm first", or null. */
export function needsConfirmation(error: unknown): string | null {
  const { code, status } = toApiError(error);
  return status === 403 && code !== null && NEEDS_CONFIRMATION.has(code)
    ? code
    : null;
}

/** `attemptsLeft` of a wrong-password answer (an extra field of the domain error). */
function attemptsLeftOf(error: unknown): number | null {
  if (!(error instanceof HttpErrorResponse)) return null;
  const body: unknown = error.error;
  if (typeof body !== 'object' || body === null || !('attemptsLeft' in body))
    return null;
  return typeof body.attemptsLeft === 'number' ? body.attemptsLeft : null;
}
