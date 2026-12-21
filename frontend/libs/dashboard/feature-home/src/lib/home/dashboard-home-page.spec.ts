import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AdminApi } from '@fr-tech/admin/data-access';
import { AuthStore } from '@fr-tech/auth/data-access';
import { DashboardLayoutStore } from '@fr-tech/dashboard/data-access-layout';
import { PhotoDropApi } from '@fr-tech/photo-drop/data-access';
import { FeatureFlags } from '@fr-tech/shared/data-access-feature-flags';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import homeEn from '../../i18n/en.json';
import homePl from '../../i18n/pl.json';
import { DashboardHomePage } from './dashboard-home-page';

describe('DashboardHomePage welcome hint', () => {
  const user = signal<{ isNewAccount: boolean } | null>(null);

  function render(lang: 'pl' | 'en' = 'pl') {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideTanStackQuery(() => new QueryClient()),
        provideI18nTesting({ home: lang === 'pl' ? homePl : homeEn }),
        {
          provide: AuthStore,
          useValue: {
            user,
            deniedModules: signal([]),
            isAdmin: signal(false),
          },
        },
        {
          provide: FeatureFlags,
          useValue: { enabled: () => signal(false) },
        },
        {
          provide: DashboardLayoutStore,
          useValue: {
            ensureLoaded: vi.fn(async () => undefined),
            loaded: signal(false),
            desktopTiles: signal([]),
            mobileTiles: signal([]),
            pinnedKeys: signal(new Set<string>()),
            isPinned: () => false,
          },
        },
        { provide: PhotoDropApi, useValue: {} },
        { provide: AdminApi, useValue: {} },
      ],
    });
    const fixture = TestBed.createComponent(DashboardHomePage);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    return {
      fixture,
      el,
      hint: () => el.querySelector('[data-testid="welcome-hint"]'),
    };
  }

  it('shows the hint only right after the account was created', async () => {
    user.set({ isNewAccount: false });
    const old = render();
    await old.fixture.whenStable();
    expect(old.hint()).toBeNull();
  });

  it('says there is no password and links to the security settings', async () => {
    user.set({ isNewAccount: true });
    const { fixture, el, hint } = render();
    await fixture.whenStable();
    expect(hint()?.textContent).toContain('Konto jest gotowe.');
    expect(hint()?.textContent).toContain('Nie ma hasła');
    const link = el.querySelector('[data-testid="welcome-set-password"]');
    expect(link?.textContent?.trim()).toBe('Ustaw hasło');
    expect(link?.getAttribute('href')).toBe('/app/settings/security#password');
  });

  it('is closed with "Zamknij" and does not come back', async () => {
    user.set({ isNewAccount: true });
    const { fixture, el, hint } = render();
    await fixture.whenStable();
    const close = [...el.querySelectorAll('button')].find(
      (button) => button.textContent?.trim() === 'Zamknij',
    );
    close?.click();
    fixture.detectChanges();
    expect(hint()).toBeNull();
  });

  it('has the English text of the mockup', async () => {
    user.set({ isNewAccount: true });
    const { fixture, hint } = render('en');
    await fixture.whenStable();
    expect(hint()?.textContent).toContain('Your account is ready.');
    expect(hint()?.textContent).toContain('Set password');
    expect(hint()?.textContent).toContain('Dismiss');
  });
});
