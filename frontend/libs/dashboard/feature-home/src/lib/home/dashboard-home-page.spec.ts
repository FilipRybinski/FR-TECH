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

describe('DashboardHomePage edit mode', () => {
  const tiles = signal([{ module: 'photo-drop', x: 1, y: 1, w: 2, h: 1 }]);
  const canUndo = signal(false);
  const layout = {
    ensureLoaded: vi.fn(async () => undefined),
    loaded: signal(true),
    desktopTiles: tiles,
    mobileTiles: tiles,
    pinnedKeys: signal(new Set<string>()),
    isPinned: () => false,
    canUndo,
    undo: vi.fn(() => true),
    add: vi.fn(() => true),
    remove: vi.fn(),
    arrange: vi.fn(() => true),
    clearHistory: vi.fn(),
    flush: vi.fn(async () => undefined),
  };

  function render(lang: 'pl' | 'en' = 'pl') {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideTanStackQuery(() => new QueryClient()),
        provideI18nTesting({ home: lang === 'pl' ? homePl : homeEn }),
        {
          provide: AuthStore,
          useValue: {
            user: signal(null),
            deniedModules: signal([]),
            isAdmin: signal(true),
          },
        },
        { provide: FeatureFlags, useValue: { enabled: () => signal(true) } },
        { provide: DashboardLayoutStore, useValue: layout },
        { provide: PhotoDropApi, useValue: {} },
        { provide: AdminApi, useValue: {} },
      ],
    });
    const fixture = TestBed.createComponent(DashboardHomePage);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const byTestId = (id: string) =>
      el.querySelector<HTMLButtonElement>(`[data-testid="${id}"]`);
    return { fixture, el, byTestId };
  }

  beforeEach(() => {
    layout.loaded.set(true);
    canUndo.set(false);
    vi.clearAllMocks();
  });

  it('shows the title, the view subtitle and only "Edytuj pulpit"', async () => {
    const { fixture, el, byTestId } = render();
    await fixture.whenStable();
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('Pulpit');
    expect(el.textContent).toContain('Twoje przypięte moduły i skróty.');
    expect(byTestId('home-edit')?.textContent?.trim()).toBe('Edytuj pulpit');
    expect(byTestId('home-add')).toBeNull();
    expect(el.querySelector('[data-testid="tile-panel"]')).toBeNull();
  });

  it('edit mode opens the panel, offers "Cofnij" disabled and "Gotowe"', async () => {
    const { fixture, el, byTestId } = render();
    await fixture.whenStable();
    byTestId('home-edit')?.click();
    await fixture.whenStable();
    expect(el.textContent).toContain('Dodaj i ustaw kafelki na siatce.');
    expect(el.querySelector('[data-testid="tile-panel"]')).not.toBeNull();
    expect(byTestId('home-add')).toBeNull();
    expect(byTestId('home-undo')?.disabled).toBe(true);
    expect(byTestId('home-done')?.textContent?.trim()).toBe('Gotowe');
    canUndo.set(true);
    await fixture.whenStable();
    expect(byTestId('home-undo')?.disabled).toBe(false);
  });

  it('closing the panel brings back "Dodaj kafelek" and says so', async () => {
    const { fixture, el, byTestId } = render();
    await fixture.whenStable();
    byTestId('home-edit')?.click();
    await fixture.whenStable();
    byTestId('panel-close')?.click();
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="tile-panel"]')).toBeNull();
    expect(byTestId('home-add')?.textContent?.trim()).toBe('Dodaj kafelek');
    expect(el.querySelector('[aria-live="polite"]')?.textContent).toContain(
      'Panel zamknięty. Pulpit nadal jest w trybie edycji.',
    );
  });

  it('adds with "+" in the panel and undoes with "Cofnij"', async () => {
    const { fixture, el, byTestId } = render();
    await fixture.whenStable();
    byTestId('home-edit')?.click();
    await fixture.whenStable();
    el.querySelector<HTMLButtonElement>('button[data-add="admin"]')?.click();
    expect(layout.add).toHaveBeenCalledWith('admin', false, undefined, null);
    canUndo.set(true);
    await fixture.whenStable();
    byTestId('home-undo')?.click();
    expect(layout.undo).toHaveBeenCalled();
    await fixture.whenStable();
    expect(el.querySelector('[aria-live="polite"]')?.textContent).toContain(
      'Cofnięto ostatnią zmianę.',
    );
  });

  it('"Gotowe" saves, closes the panel and announces the end', async () => {
    const { fixture, el, byTestId } = render();
    await fixture.whenStable();
    byTestId('home-edit')?.click();
    await fixture.whenStable();
    byTestId('home-done')?.click();
    await fixture.whenStable();
    expect(layout.flush).toHaveBeenCalled();
    expect(byTestId('home-edit')).not.toBeNull();
    expect(el.querySelector('[data-testid="tile-panel"]')).toBeNull();
    expect(el.querySelector('[aria-live="polite"]')?.textContent).toContain(
      'Zakończono edycję pulpitu.',
    );
  });

  it('has the English texts of the mockup', async () => {
    const { fixture, el, byTestId } = render('en');
    await fixture.whenStable();
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('Dashboard');
    expect(byTestId('home-edit')?.textContent?.trim()).toBe('Edit dashboard');
    byTestId('home-edit')?.click();
    await fixture.whenStable();
    expect(el.textContent).toContain('Add and arrange tiles on the grid.');
    expect(byTestId('home-undo')?.textContent?.trim()).toBe('Undo');
    expect(
      el.querySelector('button[data-add="admin"]')?.getAttribute('aria-label'),
    ).toContain('Add: ');
  });

  it('keeps "Edytuj pulpit" disabled until the layout is loaded', async () => {
    layout.loaded.set(false);
    const { fixture, el, byTestId } = render();
    await fixture.whenStable();
    expect(byTestId('home-edit')?.disabled).toBe(true);
    expect(el.querySelector('[data-testid="grid-skeleton"]')).not.toBeNull();
    layout.loaded.set(true);
    await fixture.whenStable();
    expect(byTestId('home-edit')?.disabled).toBe(false);
    expect(el.querySelector('[data-testid="grid-skeleton"]')).toBeNull();
  });
});
