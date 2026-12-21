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
    const input = root.querySelector('input');
    if (!input) throw new Error('no PIN input');
    const form = root.querySelector('form');
    if (!form) throw new Error('no form');
    return { fixture, input, form, root, sent };
  }

  function type(input: HTMLInputElement, value: string): void {
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  it('uses one native password field with one-time-code', () => {
    const { input, root } = create();
    expect(root.querySelectorAll('input')).toHaveLength(1);
    expect(input.type).toBe('password');
    expect(input.getAttribute('autocomplete')).toBe('one-time-code');
    expect(root.querySelector('label')?.getAttribute('for')).toBe(input.id);
  });

  it.each(['4821', '48210', '482610'])('sends %s on submit', (pin) => {
    const { input, form, fixture, sent } = create();
    type(input, pin);
    fixture.detectChanges();
    form.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(sent).toEqual([pin]);
  });

  it('does not send 3 digits and shows the length error until 4 are typed', () => {
    const { input, form, fixture, root, sent } = create();
    type(input, '482');
    form.dispatchEvent(new Event('submit', { cancelable: true }));
    fixture.detectChanges();
    expect(sent).toEqual([]);
    const alert = root.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Wpisz od 4 do 6 cyfr.');
    expect(input.getAttribute('aria-describedby')).toBe(alert?.id);
    type(input, '4821');
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();
  });

  it('accepts the whole code pasted', () => {
    const { input, form, fixture, sent } = create();
    const paste = new Event('paste', { cancelable: true });
    Object.defineProperty(paste, 'clipboardData', {
      value: { getData: () => ' 12-34 ' },
    });
    input.dispatchEvent(paste);
    fixture.detectChanges();
    form.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(sent).toEqual(['1234']);
  });

  it('ignores letters', () => {
    const { input, fixture } = create();
    type(input, 'a');
    fixture.detectChanges();
    expect(input.value).toBe('');
  });

  it('shows the server error under the cells and selects the PIN', () => {
    const { fixture, input, root } = create();
    type(input, '1234');
    fixture.componentRef.setInput('error', 'Nieprawidłowy kod.');
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      'Nieprawidłowy kod.',
    );
    expect(input.selectionStart).toBe(0);
    expect(input.selectionEnd).toBe(4);
  });
});
