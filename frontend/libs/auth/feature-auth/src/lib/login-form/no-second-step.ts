import { Component, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideClock } from '@ng-icons/lucide';

import { LINK_CLASS } from '../field-classes';
import { SendLinkForm } from '../shared/send-link-form';

/**
 * "Nie masz telefonu ani kodów?" (mockups A14/A15): what the delayed switch-off of two-step verification means
 * and the e-mail field that asks for the link. Nothing is requested here: the link
 * starts the request on `/disable-two-factor`, which proves the mailbox.
 */
@Component({
  selector: 'app-no-second-step',
  imports: [TranslocoDirective, NgIcon, SendLinkForm],
  viewProviders: [provideIcons({ lucideClock })],
  template: `
    <ng-container *transloco="let t">
      <div class="flex flex-col gap-1.5">
        <h2
          id="no-second-step-title"
          tabindex="-1"
          class="m-0 text-[1.75rem] font-bold tracking-[-0.03em]"
        >
          {{ t('auth.disable.title') }}
        </h2>
        <p class="m-0 text-[0.9375rem] text-muted-foreground">
          {{ t('auth.disable.lead') }}
        </p>
      </div>

      <div
        class="flex items-start gap-3 rounded-xl border border-warning/40 bg-warning/10 p-4"
      >
        <ng-icon
          name="lucideClock"
          size="18"
          class="mt-0.5 flex-none"
          aria-hidden="true"
        />
        <div class="flex flex-col gap-1 text-sm leading-relaxed">
          <span class="font-semibold">{{ t('auth.disable.delayTitle') }}</span>
          <span>{{ t('auth.disable.delayText') }}</span>
          <span>{{ t('auth.disable.cancelsOnSignIn') }}</span>
        </div>
      </div>

      <ol
        class="m-0 flex list-decimal flex-col gap-1.5 ps-5 text-sm text-muted-foreground"
      >
        <li>{{ t('auth.disable.step1') }}</li>
        <li>{{ t('auth.disable.step2') }}</li>
        <li>{{ t('auth.disable.step3') }}</li>
        <li>{{ t('auth.disable.step4') }}</li>
      </ol>

      <app-send-link-form
        kind="disableTwoFactor"
        [email]="email()"
        hint="auth.disable.hint"
        submitLabel="auth.disable.submit"
        sentText="auth.disable.sent"
      />

      <button
        type="button"
        class="self-start text-sm"
        [class]="linkClass"
        (click)="back.emit()"
      >
        {{ t('auth.disable.back') }}
      </button>
    </ng-container>
  `,
  host: { class: 'contents' },
})
export class NoSecondStep {
  /** The address typed on the sign-in form; empty after Google, then the user types it. */
  readonly email = input<string>('');
  readonly back = output<void>();
  protected readonly linkClass = LINK_CLASS;
}
