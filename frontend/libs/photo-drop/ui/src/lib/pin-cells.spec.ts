import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { PinCells } from './pin-cells';

@Component({
  imports: [PinCells],
  template: `<app-pin-cells
    inputId="pin"
    [autocomplete]="autocomplete()"
    [errored]="errored()"
    [(value)]="pin"
  />`,
})
class Host {
  readonly pin = signal('');
  readonly autocomplete = signal<'off' | 'one-time-code'>('off');
  readonly errored = signal(false);
}

function setup() {
  const fixture = TestBed.createComponent(Host);
  fixture.detectChanges();
  const root: HTMLElement = fixture.nativeElement;
  const inputs = root.querySelectorAll('input');
  const input = inputs[0];
  const cells = () =>
    [...root.querySelectorAll('[data-cell]')].map((c) => c.textContent.trim());
  return { fixture, input, inputs, cells, host: fixture.componentInstance };
}

function type(input: HTMLInputElement, value: string): void {
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

function paste(input: HTMLInputElement, text: string): Event {
  const event = new Event('paste', { cancelable: true });
  Object.defineProperty(event, 'clipboardData', {
    value: { getData: () => text },
  });
  input.dispatchEvent(event);
  return event;
}

describe('PinCells', () => {
  it('is one native password input with numeric keyboard and six hidden cells', () => {
    const { inputs, input, fixture } = setup();
    expect(inputs).toHaveLength(1);
    expect(input.type).toBe('password');
    expect(input.getAttribute('inputmode')).toBe('numeric');
    expect(input.getAttribute('maxlength')).toBe('6');
    expect(input.id).toBe('pin');
    expect(fixture.nativeElement.querySelectorAll('[data-cell]')).toHaveLength(
      6,
    );
    expect(
      fixture.nativeElement
        .querySelector('[data-testid="pin-cells"]')
        .getAttribute('aria-hidden'),
    ).toBe('true');
  });

  it('shows bullets for typed digits and drops letters', () => {
    const { input, cells, fixture, host } = setup();
    type(input, '4a8b');
    fixture.detectChanges();
    expect(input.value).toBe('48');
    expect(host.pin()).toBe('48');
    expect(cells()).toEqual(['•', '•', '', '', '', '']);
  });

  it('pastes 4 to 6 digits and cuts the rest', () => {
    const { input, fixture, host } = setup();
    const event = paste(input, ' 12-34 ');
    fixture.detectChanges();
    expect(event.defaultPrevented).toBe(true);
    expect(host.pin()).toBe('1234');
    paste(input, '9876543');
    expect(host.pin()).toBe('123498');
  });

  it('sets autocomplete from the input and marks the error', () => {
    const { input, fixture, host } = setup();
    expect(input.getAttribute('autocomplete')).toBe('off');
    host.autocomplete.set('one-time-code');
    host.errored.set(true);
    fixture.detectChanges();
    expect(input.getAttribute('autocomplete')).toBe('one-time-code');
    expect(input.getAttribute('aria-invalid')).toBe('true');
  });
});
