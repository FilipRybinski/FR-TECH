import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import {
  CookieConsentStore,
  functionalStorageAllowed,
} from '@fr-tech/shared/state';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import { CookieBanner } from './cookie-banner';

async function setup() {
  TestBed.configureTestingModule({
    providers: [provideRouter([]), provideI18nTesting()],
  });
  const fixture = TestBed.createComponent(CookieBanner);
  await fixture.whenStable();
  const el: HTMLElement = fixture.nativeElement;
  const click = async (testId: string) => {
    el.querySelector<HTMLElement>(`[data-testid="${testId}"]`)?.click();
    await fixture.whenStable();
  };
  return {
    el,
    click,
    consent: TestBed.inject(CookieConsentStore),
    banner: () => el.querySelector('[data-testid="cookie-banner"]'),
  };
}

describe('CookieBanner', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('asks a new visitor and links the cookie policy', async () => {
    const { el, banner } = await setup();
    expect(banner()?.textContent).toContain('Szanujemy Twoją prywatność');
    expect(
      el.querySelector('a[href="/terms#cookies"]')?.textContent?.trim(),
    ).toBe('Polityka cookies');
  });

  it('hides after "Akceptuj wszystkie" and allows functional storage', async () => {
    const { click, banner } = await setup();
    await click('cookie-accept-all');
    expect(banner()).toBeNull();
    expect(functionalStorageAllowed()).toBe(true);
  });

  it('hides after "Tylko niezbędne" and refuses functional storage', async () => {
    const { click, banner, consent } = await setup();
    await click('cookie-necessary-only');
    expect(banner()).toBeNull();
    expect(consent.consent()?.functional).toBe(false);
  });

  it('settings show the categories with functional off by default', async () => {
    const { el, click, consent } = await setup();
    await click('cookie-settings');
    expect(el.textContent).toContain('Niezbędne');
    expect(el.textContent).toContain('Zawsze włączone');
    expect(el.textContent).toContain('Nie używamy');
    const toggle = el.querySelector('button[role="switch"]');
    expect(toggle?.getAttribute('aria-checked')).toBe('false');
    await click('cookie-save');
    expect(consent.consent()?.functional).toBe(false);
  });

  it('the switch saves functional consent', async () => {
    const { el, click, consent } = await setup();
    await click('cookie-settings');
    el.querySelector<HTMLButtonElement>('button[role="switch"]')?.click();
    await click('cookie-save');
    expect(consent.consent()?.functional).toBe(true);
  });
});
