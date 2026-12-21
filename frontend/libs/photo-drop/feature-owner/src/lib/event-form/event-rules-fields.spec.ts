import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { form, validateStandardSchema } from '@angular/forms/signals';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import photoDropPl from '../../i18n/pl.json';
import { EventRulesFields } from './event-rules-fields';
import { emptyEventForm, eventFormSchema } from './event-form-model';

@Component({
  imports: [EventRulesFields],
  template: `<app-event-rules-fields [form]="form" />`,
})
class Host {
  readonly model = signal({ ...emptyEventForm(), requirePin: true });
  readonly form = form(this.model, (path) =>
    validateStandardSchema(path, eventFormSchema),
  );
}

describe('EventRulesFields PIN', () => {
  function create() {
    TestBed.configureTestingModule({
      providers: [provideI18nTesting({ photoDrop: photoDropPl })],
    });
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const input = fixture.nativeElement.querySelector('#pd-pin');
    if (!(input instanceof HTMLInputElement)) throw new Error('no PIN input');
    return { fixture, input };
  }

  it('is one native password field that does not autofill in the wizard', () => {
    const { fixture, input } = create();
    expect(input.type).toBe('password');
    expect(input.getAttribute('autocomplete')).toBe('off');
    expect(fixture.nativeElement.querySelectorAll('[data-cell]')).toHaveLength(
      6,
    );
  });

  it('writes the digits to the form model and marks a short PIN invalid', async () => {
    const { fixture, input } = create();
    input.value = '12';
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.componentInstance.model().pin).toBe('12');
    expect(input.getAttribute('aria-invalid')).toBe('true');
    input.value = '1234';
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.componentInstance.model().pin).toBe('1234');
    expect(input.getAttribute('aria-invalid')).toBeNull();
  });
});
