import { TestBed } from '@angular/core/testing';

import { CheckBox } from './check-box';

describe('CheckBox', () => {
  it('follows [checked] and reports clicks', async () => {
    const fixture = TestBed.createComponent(CheckBox);
    fixture.componentRef.setInput('checked', true);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const input = el.querySelector<HTMLInputElement>('input[type="checkbox"]');
    expect(input?.checked).toBe(true);
    input?.click();
    await fixture.whenStable();
    expect(fixture.componentInstance.checked()).toBe(false);
  });
});
