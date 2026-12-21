import type { IdentityDto } from '@fr-tech/shared/util-api-contracts/identity/types';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { CookieConsentStore } from '@fr-tech/shared/state';
import { HeaderMenus } from '@fr-tech/shared/ui-layout';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import dashboardPl from '../../i18n/pl.json';
import { GearMenu } from './gear-menu';

const user: IdentityDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'ala@example.pl',
  preferences: {
    theme: 'light',
    language: 'pl',
    emailNotifications: false,
    textScale: 'md',
  },
  role: 'User',
  deniedModules: [],
  googleLinked: false,
  hasPassword: true,
  twoFactorEnabled: false,
  isNewAccount: false,
};

describe('GearMenu', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ dashboard: dashboardPl }),
        {
          provide: AuthStore,
          useValue: {
            user: signal(user),
            logout: vi.fn(async () => undefined),
          },
        },
      ],
    });
  });

  async function render() {
    const fixture = TestBed.createComponent(GearMenu);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const button = () =>
      el.querySelector<HTMLButtonElement>('button[aria-label="Ustawienia"]');
    return { fixture, el, button };
  }

  it('opens the account menu with the user and "Preferencje"', async () => {
    const { fixture, el, button } = await render();
    button()?.click();
    await fixture.whenStable();
    expect(button()?.getAttribute('aria-expanded')).toBe('true');
    const menu = el.querySelector('[role="menu"]');
    expect(menu?.textContent).toContain('ala@example.pl');
    const item = menu?.querySelector('a[role="menuitem"]');
    expect(item?.getAttribute('href')).toBe('/app/preferences');
    expect(item?.textContent).toContain('Motyw, język, rozmiar tekstu');
  });

  it('links to Regulamin and Prywatność and reopens the cookie settings', async () => {
    const { fixture, el, button } = await render();
    const consent = TestBed.inject(CookieConsentStore);
    const openSettings = vi.spyOn(consent, 'openSettings');
    button()?.click();
    await fixture.whenStable();
    const terms = el.querySelector('[data-testid="gear-terms"]');
    const privacy = el.querySelector('[data-testid="gear-privacy"]');
    expect(terms?.getAttribute('href')).toBe('/terms');
    expect(privacy?.getAttribute('href')).toBe('/terms#privacy');

    el.querySelector<HTMLButtonElement>(
      '[data-testid="gear-cookies"]',
    )?.click();
    await fixture.whenStable();
    expect(openSettings).toHaveBeenCalledTimes(1);
    expect(el.querySelector('[role="menu"]')).toBeNull();
  });

  it('closes when another top-bar menu opens, and on Esc', async () => {
    const { fixture, el, button } = await render();
    const menus = TestBed.inject(HeaderMenus);
    button()?.click();
    await fixture.whenStable();
    menus.toggle('notifications');
    await fixture.whenStable();
    expect(el.querySelector('[role="menu"]')).toBeNull();

    button()?.click();
    await fixture.whenStable();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await fixture.whenStable();
    expect(el.querySelector('[role="menu"]')).toBeNull();
  });

  it('stays open when the layout has a second gear (mobile + desktop bar)', async () => {
    const first = TestBed.createComponent(GearMenu);
    const second = TestBed.createComponent(GearMenu);
    document.body.append(first.nativeElement, second.nativeElement);
    await first.whenStable();
    first.nativeElement.querySelector('button')?.click();
    await first.whenStable();
    await second.whenStable();
    expect(first.nativeElement.querySelector('[role="menu"]')).not.toBeNull();
    first.nativeElement.remove();
    second.nativeElement.remove();
  });

  it('"Wyloguj się" signs out, closes the menu and goes home', async () => {
    const { fixture, el, button } = await render();
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    button()?.click();
    await fixture.whenStable();
    const logout = el.querySelector<HTMLButtonElement>(
      '[data-testid="gear-logout"]',
    );
    expect(logout?.textContent).toContain('Wyloguj się');
    logout?.click();
    await fixture.whenStable();
    expect(TestBed.inject(AuthStore).logout).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledWith('/');
    expect(el.querySelector('[role="menu"]')).toBeNull();
  });
});
