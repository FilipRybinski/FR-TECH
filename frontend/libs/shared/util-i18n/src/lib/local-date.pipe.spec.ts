import { TestBed } from '@angular/core/testing';
import { TranslocoService } from '@jsverse/transloco';

import { LocalDatePipe } from './local-date.pipe';
import { provideI18nTesting } from './testing';

describe('LocalDatePipe', () => {
  const date = '2026-12-30T19:47:00Z';

  function pipe(): LocalDatePipe {
    TestBed.configureTestingModule({ providers: [provideI18nTesting()] });
    return TestBed.runInInjectionContext(() => new LocalDatePipe());
  }

  it('formats in Polish with the month name and 24-hour time', () => {
    const text = pipe().transform(date, 'medium');
    expect(text).toMatch(/30 gru 2026/);
    expect(text).not.toMatch(/Dec|PM|AM/);
  });

  it('formats in English after the language switch', () => {
    const value = pipe();
    TestBed.inject(TranslocoService).setActiveLang('en');
    const text = value.transform(date, 'medium');
    expect(text).toMatch(/Dec 30, 2026/);
  });

  it('gives an empty string for a missing or invalid value', () => {
    const value = pipe();
    expect(value.transform(null)).toBe('');
    expect(value.transform('not a date')).toBe('');
  });
});
