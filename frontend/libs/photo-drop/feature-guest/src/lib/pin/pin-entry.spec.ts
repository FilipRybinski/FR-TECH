import { TestBed } from '@angular/core/testing';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import guestPl from '../../i18n/pl.json';
import { PinEntry } from './pin-entry';

describe('PinEntry', () => {
  function create() {
    TestBed.configureTestingModule({
      providers: [provideI18nTesting({ guest: guestPl })],
    });
    const fixture = TestBed.createComponent(PinEntry);
    const sent: string[] = [];
    fixture.componentInstance.submitted.subscribe((pin) => sent.push(pin));
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const fields = [...root.querySelectorAll<HTMLInputElement>('input')];
    return { fixture, fields, sent };
  }

  it('moves to the next field and sends the full code', () => {
    const { fixture, fields, sent } = create();
    '4821'.split('').forEach((digit, i) => {
      fields[i].value = digit;
      fields[i].dispatchEvent(new Event('input'));
      fixture.detectChanges();
    });
    expect(sent).toEqual(['4821']);
  });

  it('accepts the whole code pasted into the first field', () => {
    const { fields, sent } = create();
    const paste = new Event('paste', { cancelable: true });
    Object.defineProperty(paste, 'clipboardData', {
      value: { getData: () => ' 12-34 ' },
    });
    fields[0].dispatchEvent(paste);
    expect(sent).toEqual(['1234']);
  });

  it('ignores letters', () => {
    const { fields, sent } = create();
    fields[0].value = 'a';
    fields[0].dispatchEvent(new Event('input'));
    expect(fields[0].value).toBe('');
    expect(sent).toEqual([]);
  });
});
