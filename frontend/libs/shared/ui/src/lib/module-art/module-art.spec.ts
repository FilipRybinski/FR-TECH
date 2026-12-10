import { TestBed } from '@angular/core/testing';

import { ModuleArt } from './module-art';

describe('ModuleArt', () => {
  it('draws the chosen illustration, hidden from screen readers', async () => {
    const fixture = TestBed.createComponent(ModuleArt);
    fixture.componentRef.setInput('kind', 'admin');
    await fixture.whenStable();
    const host: HTMLElement = fixture.nativeElement;
    expect(host.getAttribute('aria-hidden')).toBe('true');
    expect(host.querySelectorAll('path').length).toBe(2);
  });

  it('switches illustrations', async () => {
    const fixture = TestBed.createComponent(ModuleArt);
    fixture.componentRef.setInput('kind', 'pulpit');
    await fixture.whenStable();
    const host: HTMLElement = fixture.nativeElement;
    expect(host.querySelectorAll('rect').length).toBeGreaterThan(10);
  });
});
