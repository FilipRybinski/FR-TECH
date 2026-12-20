import {
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { AuthStore, safeReturnUrl } from '@myapp/auth/data-access';
import { ZardButtonComponent } from '@zard/components/button';

import { HEADING_CLASS } from '../field-classes';
import { LoginForm } from '../login-form/login-form';
import { type LoginMethod } from '../login-form/login-method-switch';
import { RegisterForm } from '../register-form/register-form';
import { AuthLayout } from '../shared/auth-layout';
import { createCooldown } from '../shared/cooldown';
import { InboxStatus } from '../shared/inbox-status';

/** Screen of the auth page; equal to the URL segment (/login, /register). */
export type AuthMode = 'login' | 'register';

/**
 * /login and /register: one page, two screens. The "Utwórz konto" and
 * "Zaloguj się" links change the URL and the other way round (the route
 * binds `mode`).
 * After requesting the registration link the card shows "Prośba przyjęta"
 * (screen 26/34, always the same text; SPEC § 4.4c).
 */
@Component({
  selector: 'app-auth-page',
  imports: [
    TranslocoDirective,
    AuthLayout,
    LoginForm,
    RegisterForm,
    InboxStatus,
    ZardButtonComponent,
  ],
  templateUrl: './auth-page.html',
  host: { class: 'contents' },
})
export class AuthPage {
  private readonly router = inject(Router);
  private readonly store = inject(AuthStore);
  private readonly transloco = inject(TranslocoService);

  protected readonly headingClass = HEADING_CLASS;

  /** From the URL segment (route matcher in auth.routes.ts). */
  readonly mode = input<AuthMode>('login');
  /** Query parameter `terms=changed`: return after the Terms changed (screen 39 warning). */
  readonly terms = input<string | undefined>(undefined);
  /** Query parameter: where to go after signing in. */
  readonly returnUrl = input<string | undefined>(undefined);

  /** The warning stays on screen 6 after the marker is gone from the address. */
  protected readonly termsChanged = signal<boolean>(false);

  protected readonly isLogin = computed(() => this.mode() !== 'register');
  protected readonly intro = computed<'login' | 'account' | 'sent'>(() =>
    this.registeredEmail() ? 'sent' : this.isLogin() ? 'login' : 'account',
  );
  protected readonly prefillEmail = signal<string>('');
  /** "Użyj kodu z e-maila" on the register screen opens the code tab. */
  protected readonly startMethod = signal<LoginMethod>('password');
  /** E-mail of the account just created; shows the inbox notice. */
  protected readonly registeredEmail = signal<string | null>(null);
  protected readonly resending = signal<boolean>(false);
  protected readonly cooldown = createCooldown();

  constructor() {
    effect(() => {
      if (this.terms() !== 'changed') return;
      this.termsChanged.set(true);
      // The marker must not stay in the address (refresh, copying, history).
      void this.router.navigate([], {
        queryParams: { terms: null },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    });
  }

  protected show(mode: AuthMode): void {
    this.startMethod.set('password');
    this.registeredEmail.set(null);
    if (mode !== this.mode()) {
      void this.router.navigate(['/', mode], {
        queryParamsHandling: 'preserve',
      });
    }
  }

  protected useCode(email: string): void {
    if (email) this.prefillEmail.set(email);
    this.show('login');
    this.startMethod.set('code');
  }

  protected onLoggedIn(): void {
    void this.router.navigateByUrl(safeReturnUrl(this.returnUrl()));
  }

  protected onRegistered(email: string): void {
    this.prefillEmail.set(email);
    this.registeredEmail.set(email);
    this.cooldown.start();
  }

  protected registeredText(email: string): string {
    return this.transloco.translate('auth.inbox.registered', { email });
  }

  protected async resend(email: string): Promise<void> {
    this.resending.set(true);
    try {
      await this.store.register({ email });
      this.cooldown.start();
    } catch {
      // Shown by the global error snackbar.
    } finally {
      this.resending.set(false);
    }
  }
}
