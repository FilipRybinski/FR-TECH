import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import landingPl from '../../i18n/pl.json';
import { LandingPage } from './landing-page';

describe('LandingPage', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ landing: landingPl }),
      ],
    });
  });

  it('renders the hero and the section anchors', async () => {
    const fixture = TestBed.createComponent(LandingPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('h1')?.textContent).toContain('kosztować');
    for (const id of ['modules', 'how-it-works']) {
      expect(el.querySelector(`#${id}`)).not.toBeNull();
    }
    const registerLinks = Array.from(
      el.querySelectorAll('a[href="/register"]'),
      (a) => a.textContent?.trim(),
    );
    expect(registerLinks).toContain('Załóż darmowe konto');
  });

  it('has no idea form, no idea anchor and keeps element ids unique', async () => {
    const fixture = TestBed.createComponent(LandingPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;

    const ids = Array.from(el.querySelectorAll('[id]'), (node) => node.id);
    expect(ids.length).toBe(new Set(ids).size);
    expect(el.querySelector('#idea')).toBeNull();
    expect(el.querySelector('form')).toBeNull();
    expect(el.querySelector('a[href$="#idea"]')).toBeNull();
    expect(el.textContent).not.toMatch(/pomys/i);
  });
});
