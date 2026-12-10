import {
  Component,
  computed,
  type ElementRef,
  input,
  output,
  signal,
  viewChildren,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { ZardButtonComponent } from '@zard/components/button';

const LENGTH = 4;

/**
 * PIN of a protected photo drop (§ 3.2): 4 digit fields, `inputmode=numeric`,
 * moves to the next field, accepts the whole code pasted into any field.
 */
@Component({
  selector: 'app-pin-entry',
  imports: [TranslocoDirective, ZardButtonComponent],
  template: `
    <form
      *transloco="let t"
      novalidate
      class="flex flex-col gap-3"
      (submit)="$event.preventDefault(); send()"
    >
      <fieldset class="m-0 flex flex-col gap-3 border-0 p-0">
        <legend class="mb-1 text-lg font-semibold">
          {{ t('guest.pin.title') }}
        </legend>
        <p class="m-0 text-sm leading-normal text-muted-foreground">
          {{ t('guest.pin.text') }}
        </p>
        <div class="flex gap-2.5">
          @for (i of positions; track i) {
            <input
              #digit
              type="text"
              inputmode="numeric"
              autocomplete="one-time-code"
              maxlength="1"
              class="size-14 rounded-xl border border-input bg-background text-center font-heading text-2xl font-bold outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 aria-invalid:border-destructive"
              [attr.aria-label]="t('guest.pin.digit', { n: i + 1 })"
              [attr.aria-invalid]="!!error()"
              [attr.aria-describedby]="error() ? 'pin-error' : null"
              [value]="digits()[i]"
              (input)="typed(i, $event)"
              (keydown.backspace)="back(i, $event)"
              (paste)="paste($event)"
            />
          }
        </div>
      </fieldset>
      @if (error(); as message) {
        <p id="pin-error" role="alert" class="m-0 text-sm text-destructive">
          {{ message }}
        </p>
      }
      <button
        z-button
        type="submit"
        class="self-start"
        [zDisabled]="!complete() || busy()"
      >
        {{ busy() ? t('guest.pin.checking') : t('guest.pin.submit') }}
      </button>
    </form>
  `,
})
export class PinEntry {
  readonly busy = input(false);
  /** Translated message under the fields. */
  readonly error = input<string | null>(null);
  readonly submitted = output<string>();

  protected readonly positions = Array.from({ length: LENGTH }, (_, i) => i);
  protected readonly digits = signal<string[]>(
    Array.from({ length: LENGTH }, () => ''),
  );
  protected readonly complete = computed(() =>
    this.digits().every((d) => d !== ''),
  );
  private readonly fields = viewChildren<ElementRef<HTMLInputElement>>('digit');

  protected typed(index: number, event: Event): void {
    const target = event.target;
    if (!(target instanceof HTMLInputElement)) return;
    const value = target.value.replace(/\D/g, '');
    if (value.length > 1) {
      this.fill(value, index);
      return;
    }
    target.value = value;
    this.set(index, value);
    if (value) this.focus(index + 1);
    if (this.complete()) this.send();
  }

  protected back(index: number, event: Event): void {
    if (this.digits()[index] === '' && index > 0) {
      event.preventDefault();
      this.set(index - 1, '');
      this.focus(index - 1);
    }
  }

  protected paste(event: ClipboardEvent): void {
    const text = event.clipboardData?.getData('text') ?? '';
    const value = text.replace(/\D/g, '');
    if (!value) return;
    event.preventDefault();
    this.fill(value, 0);
  }

  protected send(): void {
    if (this.complete() && !this.busy())
      this.submitted.emit(this.digits().join(''));
  }

  private fill(value: string, from: number): void {
    const next = [...this.digits()];
    for (let i = 0; i < value.length && from + i < LENGTH; i++)
      next[from + i] = value.charAt(i);
    this.digits.set(next);
    this.focus(Math.min(from + value.length, LENGTH - 1));
    if (this.complete()) this.send();
  }

  private set(index: number, value: string): void {
    this.digits.update((all) => all.map((d, i) => (i === index ? value : d)));
  }

  private focus(index: number): void {
    this.fields()[index]?.nativeElement.focus();
  }
}
