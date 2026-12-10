import { TestBed } from '@angular/core/testing';

import { DateTimeField } from './date-time-field';

describe('DateTimeField', () => {
  async function render(value: string, withTime: boolean) {
    const fixture = TestBed.createComponent(DateTimeField);
    fixture.componentRef.setInput('value', value);
    fixture.componentRef.setInput('withTime', withTime);
    fixture.componentRef.setInput('locale', 'pl');
    fixture.componentRef.setInput('clearLabel', 'Wyczyść datę');
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el };
  }

  it('shows a date picker instead of a native date input', async () => {
    const { el } = await render('2026-12-24', false);
    expect(el.querySelector('input[type="date"]')).toBeNull();
    expect(el.querySelector('z-date-picker')?.textContent).toContain(
      '24 grudnia 2026',
    );
    expect(el.querySelector('z-select')).toBeNull();
  });

  it('picking a day keeps the chosen hour, or puts in the default one', async () => {
    const { fixture } = await render('', true);
    const field = fixture.componentInstance;
    field['onDate'](new Date(2026, 11, 24));
    expect(field.value()).toBe('2026-12-24T12:00');
    field['onTime']('20:30');
    expect(field.value()).toBe('2026-12-24T20:30');
    field['onDate'](new Date(2026, 11, 31));
    expect(field.value()).toBe('2026-12-31T20:30');
    expect(field.touched()).toBe(true);
  });

  it('keeps a saved hour off the 30-minute grid selectable', async () => {
    const { fixture } = await render('2026-12-24T10:33', true);
    expect(fixture.componentInstance['slots']()).toContain('10:33');
  });

  it('the clear button empties the value', async () => {
    const { fixture, el } = await render('2026-12-24T20:00', true);
    el.querySelector<HTMLButtonElement>(
      'button[aria-label="Wyczyść datę"]',
    )?.click();
    await fixture.whenStable();
    expect(fixture.componentInstance.value()).toBe('');
    expect(el.querySelector('button[aria-label="Wyczyść datę"]')).toBeNull();
  });
});
