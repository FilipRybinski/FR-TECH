import {
  Component,
  effect,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { PIN_MIN, PinCells } from '@fr-tech/photo-drop/ui';
import { ZardButtonComponent } from '@zard/components/button';

/**
 * PIN of a protected photo drop: the shared `PinCells` (one native field,
 * 4 to 6 digits, `one-time-code`). The owner may set 4 to 6 digits, so the
 * code is sent with the button or Enter, never automatically. A wrong PIN
 * selects the text, a too short one shows the length error.
 */
@Component({
  selector: 'app-pin-entry',
  imports: [TranslocoDirective, ZardButtonComponent, PinCells],
  template: `
    <form
      *transloco="let t"
      novalidate
      class="flex flex-col gap-3"
      (submit)="$event.preventDefault(); send()"
    >
      <h2 class="m-0 text-lg font-semibold">{{ t('guest.pin.title') }}</h2>
      <p class="m-0 text-sm leading-normal text-muted-foreground">
        {{ t('guest.pin.text') }}
      </p>
      <div class="flex flex-col gap-2">
        <label for="guest-pin" class="text-sm font-medium">{{
          t('guest.pin.label')
        }}</label>
        <app-pin-cells
          #cells
          inputId="guest-pin"
          autocomplete="one-time-code"
          [errored]="tooShort() || !!error()"
          [describedBy]="tooShort() || error() ? 'guest-pin-error' : null"
          [(value)]="pin"
          (valueChange)="typed($event)"
        />
        @if (tooShort()) {
          <p
            id="guest-pin-error"
            role="alert"
            class="m-0 text-sm text-destructive"
          >
            {{ t('guest.pin.length') }}
          </p>
        } @else if (error(); as text) {
          <p
            id="guest-pin-error"
            role="alert"
            class="m-0 text-sm text-destructive"
          >
            {{ text }}
          </p>
        }
      </div>
      <button
        z-button
        type="submit"
        class="min-h-11 self-start"
        [zDisabled]="busy()"
      >
        {{ busy() ? t('guest.pin.checking') : t('guest.pin.submit') }}
      </button>
    </form>
  `,
})
export class PinEntry {
  readonly busy = input(false);
  /** Translated message under the cells (wrong PIN, locked…). */
  readonly error = input<string | null>(null);
  readonly submitted = output<string>();

  protected readonly pin = signal('');
  protected readonly tooShort = signal(false);
  private readonly cells = viewChild.required<PinCells>('cells');

  constructor() {
    // A new server error selects the typed PIN, so the next try overwrites it.
    effect(() => {
      if (this.error()) untracked(() => this.cells().selectAll());
    });
  }

  /** Typing the 4th digit clears the length error. */
  protected typed(value: string): void {
    if (value.length >= PIN_MIN) this.tooShort.set(false);
  }

  protected send(): void {
    if (this.busy()) return;
    if (this.pin().length < PIN_MIN) {
      this.tooShort.set(true);
      this.cells().focus();
      return;
    }
    this.submitted.emit(this.pin());
  }
}
