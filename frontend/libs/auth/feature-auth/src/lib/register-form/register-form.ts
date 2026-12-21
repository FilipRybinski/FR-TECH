import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, output, signal } from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validateStandardSchema,
} from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMail, lucideUser } from '@ng-icons/lucide';
import { AuthStore } from '@fr-tech/auth/data-access';
import { fieldErrorKey } from '@fr-tech/shared/util-i18n';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import { type AuthKey, isAuthKey } from '../auth-keys';
import {
  CENTER_LINK_CLASS,
  ERROR_CLASS,
  FIELD_CLASS,
  HEADING_CLASS,
  LABEL_CLASS,
  LINK_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { emailSchema, type EmailModel } from '../form-schemas';

/**
 * Registration, step 1 of 3 (screen 6): only the address. The backend always
 * answers 204 (it does not tell whether the account exists), the password and
 * the Terms come after the link from the message (/complete-sign-up).
 */
@Component({
  selector: 'app-register-form',
  imports: [
    FormField,
    FormRoot,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardInputComponent,
  ],
  viewProviders: [provideIcons({ lucideMail, lucideUser })],
  templateUrl: './register-form.html',
})
export class RegisterForm {
  private readonly store = inject(AuthStore);

  /** Show the warning "Regulamin się zmienił" (return from `/register?terms=changed`). */
  readonly termsChanged = input<boolean>(false);
  /** Emits the address the link was requested for. */
  readonly registered = output<string>();
  readonly switchToLogin = output<void>();
  /** "Użyj kodu z e-maila": the code tab of the sign-in, with the typed address. */
  readonly switchToCode = output<string>();

  private readonly model = signal<EmailModel>({ email: '' });
  protected readonly form = form(
    this.model,
    (path) => validateStandardSchema(path, emailSchema),
    {
      submission: {
        action: async () => {
          await this.send();
          return undefined;
        },
      },
    },
  );

  protected readonly serverError = signal<AuthKey | null>(null);

  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;
  protected readonly centerLinkClass = CENTER_LINK_CLASS;
  protected readonly headingClass = HEADING_CLASS;

  protected error(): AuthKey | null {
    return fieldErrorKey(this.form.email(), isAuthKey, 'auth.errors.generic');
  }

  protected useCode(): void {
    this.switchToCode.emit(this.model().email.trim());
  }

  private async send(): Promise<void> {
    this.serverError.set(null);
    const email = this.model().email.trim();
    try {
      await this.store.register({ email });
      this.registered.emit(email);
    } catch (error) {
      // 429 (limit per network, screen 31) is shown here; network / 5xx is in the global snackbar.
      this.serverError.set(
        error instanceof HttpErrorResponse && error.status === 429
          ? 'auth.register.limit'
          : null,
      );
    }
  }
}
