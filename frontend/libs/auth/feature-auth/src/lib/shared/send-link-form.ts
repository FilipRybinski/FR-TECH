import { Component, inject, input, linkedSignal, signal } from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validateStandardSchema,
} from '@angular/forms/signals';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  AuthStore,
  toTwoFactorDisableFailure,
} from '@fr-tech/auth/data-access';
import { fieldErrorKey } from '@fr-tech/shared/util-i18n';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import { type AuthKey, isAuthKey } from '../auth-keys';
import {
  ERROR_CLASS,
  FIELD_CLASS,
  LABEL_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { emailSchema, type EmailModel } from '../form-schemas';
import { createCooldown } from './cooldown';
import { InboxStatus } from './inbox-status';

/** Which link the form asks for. */
export type LinkKind = 'reset' | 'disableTwoFactor';

/**
 * E-mail field + "Wyślij link" for a new password reset link. After sending: always the same "Sprawdź skrzynkę" (the backend
 * answers 204 whether the account exists or not) and "wyślij ponownie"
 * after 60 s.
 */
@Component({
  selector: 'app-send-link-form',
  imports: [
    FormField,
    FormRoot,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
    InboxStatus,
  ],
  templateUrl: './send-link-form.html',
  host: { class: 'contents' },
})
export class SendLinkForm {
  private readonly store = inject(AuthStore);
  private readonly transloco = inject(TranslocoService);

  readonly kind = input.required<LinkKind>();
  readonly email = input<string>('');
  readonly hint = input.required<AuthKey>();
  readonly submitLabel = input.required<AuthKey>();
  /** Text of the "Sprawdź skrzynkę" box. */
  readonly sentText = input.required<AuthKey>();

  private readonly model = linkedSignal<EmailModel>(() => ({
    email: this.email(),
  }));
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

  protected readonly sent = signal<boolean>(false);
  protected readonly sending = signal<boolean>(false);
  /** Only `disableTwoFactor`: its failures are explained here, the reset form leaves them to the snackbar. */
  protected readonly failure = signal<AuthKey | null>(null);
  protected readonly cooldown = createCooldown();

  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly inputId = `send-link-email-${nextId++}`;

  protected error(): AuthKey | null {
    return fieldErrorKey(this.form.email(), isAuthKey, 'auth.errors.generic');
  }

  protected sentMessage(): string {
    return this.transloco.translate(this.sentText());
  }

  protected async send(): Promise<void> {
    if (this.sending() || this.cooldown.active()) return;
    const email = this.model().email.trim();
    this.sending.set(true);
    this.failure.set(null);
    try {
      if (this.kind() === 'disableTwoFactor') {
        await this.store.requestTwoFactorDisableLink(email);
      } else {
        await this.store.forgotPassword(email);
      }
      this.sent.set(true);
      this.cooldown.start();
    } catch (error) {
      // Reset: shown by the global error snackbar; either way the form stays for another try.
      if (this.kind() === 'disableTwoFactor') {
        this.failure.set(
          toTwoFactorDisableFailure(error) === 'unavailable'
            ? 'auth.disable.unavailable'
            : 'auth.disable.requestFailed',
        );
      }
    } finally {
      this.sending.set(false);
    }
  }
}

let nextId = 0;
