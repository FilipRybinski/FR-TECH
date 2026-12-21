import {
  booleanAttribute,
  Component,
  computed,
  input,
  model,
} from '@angular/core';
import type { FormValueControl } from '@angular/forms/signals';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import { ZardDatePickerComponent } from '@zard/components/date-picker';
import {
  ZardSelectComponent,
  ZardSelectItemComponent,
} from '@zard/components/select';

/** Step of the time list, in minutes. */
const TIME_STEP = 30;

const pad = (value: number): string => String(value).padStart(2, '0');

/** `yyyy-MM-dd` of a local date. */
function toDateValue(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** Local date of `yyyy-MM-dd` (null for anything else). */
function parseDateValue(value: string): Date | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(value);
  if (!match) return null;
  const date = new Date(
    Number(match[1]),
    Number(match[2]) - 1,
    Number(match[3]),
  );
  return Number.isNaN(date.getTime()) ? null : date;
}

function timeSlots(current: string): string[] {
  const slots: string[] = [];
  for (let minutes = 0; minutes < 24 * 60; minutes += TIME_STEP) {
    slots.push(`${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}`);
  }
  // A saved time off the grid (e.g. 10:33) stays selectable.
  if (current && !slots.includes(current)) {
    slots.push(current);
    slots.sort();
  }
  return slots;
}

/**
 * Date (and optionally time) field built from zard/ui: a date picker and a
 * select with the time every 30 minutes, plus a clear button. Works with
 * Signal Forms (`[formField]`) on a string model in the format of the native
 * inputs it replaces: `yyyy-MM-dd` (date) or `yyyy-MM-ddTHH:mm` (`withTime`,
 * local time), empty = no value.
 */
@Component({
  selector: 'app-date-time-field',
  imports: [
    NgIcon,
    ZardDatePickerComponent,
    ZardSelectComponent,
    ZardSelectItemComponent,
  ],
  viewProviders: [provideIcons({ lucideX })],
  template: `
    <z-date-picker
      class="min-w-0 flex-1"
      zIcon="calendar"
      [zId]="zId()"
      [zFormat]="format()"
      [zLocale]="locale()"
      [zPlaceholder]="placeholder()"
      [minDate]="minDate()"
      [value]="date()"
      [disabled]="disabled()"
      [attr.aria-invalid]="invalid() ? true : null"
      (dateChange)="onDate($event)"
    />
    @if (withTime()) {
      <z-select
        class="w-28 flex-none"
        [zValue]="time()"
        [zPlaceholder]="timePlaceholder()"
        [zLabel]="timeLabel()"
        [zDisabled]="disabled() || !date()"
        [zInvalid]="invalid()"
        (zSelectionChange)="onTime($event)"
      >
        @for (slot of slots(); track slot) {
          <z-select-item [zValue]="slot">{{ slot }}</z-select-item>
        }
      </z-select>
    }
    @if (value() && !disabled()) {
      <button
        type="button"
        class="inline-flex size-10 flex-none items-center justify-center rounded-lg text-muted-foreground outline-none hover:bg-accent hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/50"
        [attr.aria-label]="clearLabel()"
        [title]="clearLabel()"
        (click)="clear()"
      >
        <ng-icon name="lucideX" size="16" aria-hidden="true" />
      </button>
    }
  `,
  host: {
    class: 'flex w-full items-center gap-2 [&_button]:min-h-11',
    '[attr.data-invalid]': 'invalid() ? "" : null',
  },
})
export class DateTimeField implements FormValueControl<string> {
  readonly value = model<string>('');
  readonly touched = model<boolean>(false);
  readonly disabled = input<boolean>(false);
  readonly invalid = input<boolean>(false);

  /** Id of the date button, for `<label for>`. */
  readonly zId = input<string>('');
  readonly withTime = input(false, { transform: booleanAttribute });
  /** Earliest day to pick (days before are disabled). */
  readonly minDate = input<Date | null>(null);
  readonly locale = input<string | undefined>(undefined);
  readonly placeholder = input<string>('');
  readonly timePlaceholder = input<string>('--:--');
  readonly timeLabel = input<string>('');
  readonly clearLabel = input<string>('');
  /** Hour put in when a day is picked and no hour is chosen yet. */
  readonly defaultTime = input<string>('12:00');

  protected readonly format = computed(() =>
    this.locale()?.startsWith('en') ? 'MMMM d, yyyy' : 'd MMMM yyyy',
  );
  protected readonly date = computed(() => parseDateValue(this.value()));
  protected readonly time = computed(() => {
    const match = /T(\d{2}:\d{2})/.exec(this.value());
    return match ? match[1] : '';
  });
  protected readonly slots = computed(() => timeSlots(this.time()));

  protected onDate(picked: unknown): void {
    if (!(picked instanceof Date)) {
      this.clear();
      return;
    }
    const day = toDateValue(picked);
    this.set(
      this.withTime() ? `${day}T${this.time() || this.defaultTime()}` : day,
    );
  }

  protected onTime(picked: string | string[]): void {
    const day = this.date();
    if (!day || typeof picked !== 'string') return;
    this.set(`${toDateValue(day)}T${picked}`);
  }

  protected clear(): void {
    this.set('');
  }

  private set(value: string): void {
    this.value.set(value);
    this.touched.set(true);
  }
}
