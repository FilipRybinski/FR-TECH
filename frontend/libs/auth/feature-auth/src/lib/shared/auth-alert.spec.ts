import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { AuthAlert } from './auth-alert';
import { AuthSteps } from './auth-steps';

@Component({
  imports: [AuthAlert, AuthSteps],
  template: `
    <app-auth-alert tone="err" title="Tytuł">Treść</app-auth-alert>
    <app-auth-alert tone="ok">Gotowe</app-auth-alert>
    <app-auth-steps [current]="1" [total]="2" label="Krok 1 z 2" />
  `,
})
class Host {}

describe('AuthAlert and AuthSteps', () => {
  async function render(): Promise<HTMLElement> {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    return fixture.nativeElement;
  }

  it('announces errors and shows the title with the text', async () => {
    const [err] = (await render()).querySelectorAll('app-auth-alert');
    expect(err.getAttribute('role')).toBe('alert');
    expect(err.querySelector('strong')?.textContent).toBe('Tytuł');
    expect(err.textContent).toContain('Treść');
  });

  it('keeps a success box as a polite status without a title', async () => {
    const ok = (await render()).querySelectorAll('app-auth-alert')[1];
    expect(ok.getAttribute('role')).toBe('status');
    expect(ok.querySelector('strong')).toBeNull();
  });

  it('fills the bars up to the current step and shows the label', async () => {
    const steps = (await render()).querySelector('app-auth-steps');
    const bars = steps?.querySelectorAll('.h-1\\.5');
    expect(bars).toHaveLength(2);
    expect(bars?.[0].className).toContain('bg-primary');
    expect(bars?.[1].className).toContain('bg-border');
    expect(steps?.textContent).toContain('Krok 1 z 2');
  });
});
