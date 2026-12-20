import { Pipe, type PipeTransform, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';

/** Presets of {@link LocalDatePipe}: date and time, short numeric date and time, long date only. */
export type LocalDateFormat = 'medium' | 'short' | 'longDate';

const OPTIONS: Record<LocalDateFormat, Intl.DateTimeFormatOptions> = {
  medium: {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  },
  short: { dateStyle: 'short', timeStyle: 'short' },
  longDate: { dateStyle: 'long' },
};

/**
 * Date in the language of the interface (Polish "30 gru 2026, 20:47", English "Dec 30, 2026, 8:47 PM").
 * Angular's `date` pipe only knows the locales registered at build time (en-US), so it showed English
 * dates in the Polish interface. Impure on purpose: it follows the language switch.
 */
@Pipe({ name: 'localDate', pure: false })
export class LocalDatePipe implements PipeTransform {
  private readonly transloco = inject(TranslocoService);
  private readonly lang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  transform(
    value: string | number | Date | null | undefined,
    format: LocalDateFormat = 'medium',
  ): string {
    if (value === null || value === undefined || value === '') return '';
    const date = value instanceof Date ? value : new Date(value);
    if (Number.isNaN(date.getTime())) return '';
    return new Intl.DateTimeFormat(this.lang(), OPTIONS[format]).format(date);
  }
}
