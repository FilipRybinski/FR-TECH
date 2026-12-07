import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthApi, AuthStore, PreferencesSync } from '@myapp/auth/data-access';
import { PreferencesStore, SnackbarStore } from '@myapp/shared/state';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import dashboardPl from '../../i18n/pl.json';
import { PreferencesPage } from './preferences-page';

describe('PreferencesPage', () => {
  const sync = { settled: vi.fn(async () => true) };

  beforeEach(() => {
    localStorage.clear();
    sync.settled.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthApi, useValue: { googleAvailable: async () => false } },
        { provide: AuthStore, useValue: { user: signal(null) } },
        provideI18nTesting({ dashboard: dashboardPl }),
        { provide: PreferencesSync, useValue: sync },
      ],
    });
  });

  async function render() {
    const fixture = TestBed.createComponent(PreferencesPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const radio = (text: string) =>
      [...el.querySelectorAll<HTMLButtonElement>('[role="radio"]')].find((b) =>
        b.textContent?.includes(text),
      );
    return { fixture, el, radio };
  }

  it('changes the theme and confirms the save', async () => {
    const { fixture, radio } = await render();
    radio('Systemowy')?.click();
    await fixture.whenStable();
    expect(TestBed.inject(PreferencesStore).theme()).toBe('system');
    expect(radio('Systemowy')?.getAttribute('aria-checked')).toBe('true');
    expect(TestBed.inject(SnackbarStore).messages().at(-1)).toMatchObject({
      variant: 'success',
      title: 'Zapisano zmiany',
    });
  });

  it('moves the choice with the arrow keys', async () => {
    const { fixture, radio } = await render();
    const dark = radio('Ciemny');
    dark?.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }),
    );
    await fixture.whenStable();
    expect(TestBed.inject(PreferencesStore).theme()).toBe('system');
  });

  it('offers connecting Google as a button with the Google logo', async () => {
    TestBed.overrideProvider(AuthApi, {
      useValue: { googleAvailable: async () => true },
    });
    const { fixture, el } = await render();
    await fixture.whenStable();
    const link = el.querySelector<HTMLAnchorElement>(
      'a[href="/Identity/Google/Start?link=true"]',
    );
    expect(link?.hasAttribute('z-button')).toBe(true);
    expect(link?.textContent).toContain('Połącz konto Google');
    expect(link?.querySelector('img')?.getAttribute('src')).toBe(
      '/icons/google.svg',
    );
  });

  it('shows a connected Google account instead of the connect button', async () => {
    TestBed.overrideProvider(AuthApi, {
      useValue: { googleAvailable: async () => true },
    });
    TestBed.overrideProvider(AuthStore, {
      useValue: { user: signal({ googleLinked: true }) },
    });
    const { fixture, el } = await render();
    await fixture.whenStable();
    expect(el.querySelector('a[href^="/Identity/Google/Start"]')).toBeNull();
    expect(
      el.querySelector('[data-testid="google-linked"]')?.textContent,
    ).toContain('Konto Google jest połączone');
  });

  it('switches e-mail notifications; no "saved" after a failed save', async () => {
    sync.settled.mockResolvedValue(false);
    const { fixture, el } = await render();
    const toggle = el.querySelector<HTMLButtonElement>('[role="switch"]');
    expect(toggle?.getAttribute('aria-checked')).toBe('true');
    toggle?.click();
    await fixture.whenStable();
    expect(toggle?.getAttribute('aria-checked')).toBe('false');
    expect(TestBed.inject(SnackbarStore).messages()).toHaveLength(0);
  });
});
