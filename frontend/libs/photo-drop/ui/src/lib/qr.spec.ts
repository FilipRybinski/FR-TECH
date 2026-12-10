import { TestBed } from '@angular/core/testing';

import { Qr, qrMatrix, qrSvgFile } from './qr';

describe('QR', () => {
  it('encodes a guest link as square modules with a quiet zone', () => {
    const m = qrMatrix('https://fr-tech.pl/e/ABC123');
    expect(m.size).toBeGreaterThanOrEqual(25);
    expect(m.path.startsWith('M2 2h1v1h-1z')).toBe(true);
  });

  it('builds a standalone SVG file', () => {
    expect(qrSvgFile('x')).toMatch(
      /^<svg xmlns="http:\/\/www.w3.org\/2000\/svg"/,
    );
  });

  it('draws an accessible, optionally inactive code', async () => {
    const fixture = TestBed.createComponent(Qr);
    fixture.componentRef.setInput('value', 'https://fr-tech.pl/e/ABC');
    fixture.componentRef.setInput('label', 'Kod QR');
    fixture.componentRef.setInput('inactive', 'Nieaktywny');
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('svg')?.getAttribute('aria-label')).toBe('Kod QR');
    expect(el.textContent).toContain('Nieaktywny');
  });
});
