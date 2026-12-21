import {
  Component,
  computed,
  type ElementRef,
  input,
  model,
  signal,
  viewChild,
} from '@angular/core';
import type { FormValueControl } from '@angular/forms/signals';

export const PIN_MIN = 4;
const PIN_MAX = 6;

const CELLS = Array.from({ length: PIN_MAX }, (_, i) => i);

/** Digits only, at most `PIN_MAX`. */
function cleanPin(raw: string): string {
  return raw.replace(/\D/g, '').slice(0, PIN_MAX);
}

/**
 * PIN field: six visual cells over ONE native `input type=password`
 * (`inputmode=numeric`, 4 to 6 digits). Selection, editing, pasting and the
 * password manager keep working because the cells are `aria-hidden` and only
 * show the native value as bullets. Works with Signal Forms (`[formField]`)
 * and with `[(value)]`. `autocomplete` is `one-time-code` for a guest and `off`
 * where the owner sets the PIN.
 */
@Component({
  selector: 'app-pin-cells',
  template: `
    <div class="relative min-w-0">
      <input
        #field
        type="password"
        inputmode="numeric"
        class="absolute inset-0 z-10 m-0 size-full cursor-text opacity-0"
        style="font-size: 16px"
        [id]="inputId()"
        [attr.maxlength]="digits"
        [attr.pattern]="'[0-9]{4,6}'"
        [attr.autocomplete]="autocomplete()"
        [attr.aria-invalid]="invalid() || errored() ? 'true' : null"
        [attr.aria-describedby]="describedBy()"
        [disabled]="disabled()"
        [value]="value()"
        (input)="typed()"
        (paste)="paste($event)"
        (click)="clicked($event)"
        (keyup)="sync()"
        (select)="sync()"
        (focus)="focused.set(true); sync()"
        (blur)="focused.set(false); touched.set(true)"
      />
      <div
        class="grid grid-cols-6 gap-1 sm:gap-2"
        aria-hidden="true"
        data-testid="pin-cells"
      >
        @for (i of cells; track i) {
          <span
            data-cell
            class="grid h-11 place-items-center rounded-lg border bg-background text-lg text-foreground"
            [class]="cellClass(i)"
            [attr.data-caret]="isCaret(i) ? '' : null"
            [attr.data-selected]="isSelected(i) ? '' : null"
            >{{ value().charAt(i) ? '•' : '' }}</span
          >
        }
      </div>
    </div>
  `,
  host: { class: 'block w-full max-w-[330px]' },
})
export class PinCells implements FormValueControl<string> {
  readonly value = model('');
  readonly touched = model(false);
  readonly disabled = input(false);
  readonly invalid = input(false);
  /** Error shown from outside (e.g. a missing PIN) next to the form state. */
  readonly errored = input(false);
  /** Id of the native input, for `<label for>`. */
  readonly inputId = input.required<string>();
  readonly autocomplete = input<'off' | 'one-time-code'>('off');
  /** Id of the element with the error text (`aria-describedby`). */
  readonly describedBy = input<string | null>(null);

  protected readonly digits = PIN_MAX;
  protected readonly cells = CELLS;
  protected readonly focused = signal(false);
  private readonly start = signal(0);
  private readonly end = signal(0);
  private readonly field =
    viewChild.required<ElementRef<HTMLInputElement>>('field');
  protected readonly hasError = computed(
    () => this.invalid() || this.errored(),
  );

  protected cellClass(index: number): string {
    const border = this.hasError() ? 'border-destructive' : 'border-input';
    const optional =
      index >= PIN_MIN && !this.value().charAt(index) ? 'border-dashed' : '';
    const caret = this.isCaret(index)
      ? 'outline-2 outline-ring outline-offset-1'
      : '';
    const selected = this.isSelected(index) ? 'bg-accent' : '';
    return `${border} ${optional} ${caret} ${selected}`;
  }

  protected isCaret(index: number): boolean {
    return this.focused() && index === Math.min(this.start(), PIN_MAX - 1);
  }

  protected isSelected(index: number): boolean {
    return this.focused() && index >= this.start() && index < this.end();
  }

  /** Moves focus into the field (e.g. after a validation error). */
  focus(): void {
    this.field().nativeElement.focus();
  }

  /** Selects the whole PIN, so the next try overwrites a wrong one. */
  selectAll(): void {
    const input = this.field().nativeElement;
    input.focus();
    input.select();
    this.sync();
  }

  protected typed(): void {
    const input = this.field().nativeElement;
    const raw = input.value;
    const digits = cleanPin(raw);
    if (digits !== raw) {
      const caret = cleanPin(
        raw.slice(0, input.selectionStart ?? raw.length),
      ).length;
      input.value = digits;
      input.setSelectionRange(caret, caret);
    }
    this.value.set(digits);
    this.sync();
  }

  protected paste(event: ClipboardEvent): void {
    const text = event.clipboardData?.getData('text') ?? '';
    const digits = text.replace(/\D/g, '');
    event.preventDefault();
    if (!digits) return;
    const input = this.field().nativeElement;
    const from = input.selectionStart ?? input.value.length;
    const to = input.selectionEnd ?? from;
    const next = cleanPin(
      input.value.slice(0, from) + digits + input.value.slice(to),
    );
    input.value = next;
    const caret = Math.min(from + digits.length, next.length);
    input.setSelectionRange(caret, caret);
    this.value.set(next);
    this.sync();
  }

  /** A single click puts the caret at the cell that was hit. */
  protected clicked(event: MouseEvent): void {
    if (event.detail === 1 && !event.shiftKey) {
      const input = this.field().nativeElement;
      const cells = Array.from(
        input.parentElement?.querySelectorAll('[data-cell]') ?? [],
      );
      const hit = cells.findIndex(
        (cell) => event.clientX < cell.getBoundingClientRect().right,
      );
      const caret =
        hit < 0 ? input.value.length : Math.min(hit, input.value.length);
      input.setSelectionRange(caret, caret);
    }
    this.sync();
  }

  private sync(): void {
    const input = this.field().nativeElement;
    const start = input.selectionStart ?? input.value.length;
    this.start.set(start);
    this.end.set(input.selectionEnd ?? start);
  }
}
