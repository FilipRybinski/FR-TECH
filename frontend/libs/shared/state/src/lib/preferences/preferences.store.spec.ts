import { TestBed } from '@angular/core/testing';
import { TranslocoService } from '@jsverse/transloco';
import { injectDispatch } from '@ngrx/signals/events';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import { preferencesEvents } from './preferences.events';
import { PreferencesStore } from './preferences.store';

function setup() {
  TestBed.configureTestingModule({ providers: [provideI18nTesting()] });
  const store = TestBed.inject(PreferencesStore);
  const dispatch = TestBed.runInInjectionContext(() =>
    injectDispatch(preferencesEvents),
  );
  TestBed.tick();
  return { store, dispatch };
}

function browserLanguages(languages: string[]): void {
  vi.spyOn(navigator, 'languages', 'get').mockReturnValue(languages);
}

describe('PreferencesStore', () => {
  beforeEach(() => {
    localStorage.clear();
    browserLanguages(['pl-PL']);
  });
  afterEach(() => vi.restoreAllMocks());

  it('first visit: a Polish browser gets Polish', () => {
    browserLanguages(['pl-PL']);
    const { store } = setup();
    expect(store.language()).toBe('pl');
    expect(document.documentElement.lang).toBe('pl');
  });

  it('first visit: any other browser gets English, without pinning it', () => {
    browserLanguages(['de-DE']);
    const { store } = setup();
    expect(store.language()).toBe('en');
    expect(document.documentElement.lang).toBe('en');
    expect(localStorage.getItem('lang')).toBeNull();
  });

  it('a manual choice beats the browser and survives a reload', () => {
    browserLanguages(['en-US']);
    const { dispatch } = setup();
    dispatch.languageSelected('pl');
    TestBed.tick();
    expect(localStorage.getItem('lang')).toBe('pl');
    TestBed.resetTestingModule();
    const { store } = setup();
    expect(store.language()).toBe('pl');
  });

  it('starts dark and Polish, and applies it to the page', () => {
    const { store } = setup();
    expect(store.theme()).toBe('dark');
    expect(store.language()).toBe('pl');
    expect(document.documentElement.classList.contains('dark')).toBe(true);
    expect(document.documentElement.lang).toBe('pl');
  });

  it('restores the stored choice', () => {
    localStorage.setItem('theme', 'light');
    localStorage.setItem('lang', 'en');
    const { store } = setup();
    expect(store.theme()).toBe('light');
    expect(store.language()).toBe('en');
  });

  it('initializes the translator from the stored language before views subscribe', () => {
    localStorage.setItem('lang', 'en');
    TestBed.configureTestingModule({ providers: [provideI18nTesting()] });
    TestBed.inject(PreferencesStore);
    expect(TestBed.inject(TranslocoService).getActiveLang()).toBe('en');
  });

  it('ignores invalid stored values', () => {
    localStorage.setItem('theme', 'purple');
    localStorage.setItem('lang', 'de');
    const { store } = setup();
    expect(store.theme()).toBe('dark');
    expect(store.language()).toBe('pl');
  });

  it('applies the text size to <html> and remembers it (D-U9)', () => {
    const { store, dispatch } = setup();
    expect(store.textScale()).toBe('md');
    expect(document.documentElement.dataset['textScale']).toBe('md');

    dispatch.textScaleSelected('xl');
    TestBed.tick();
    expect(store.textScale()).toBe('xl');
    expect(document.documentElement.dataset['textScale']).toBe('xl');
    expect(localStorage.getItem('textScale')).toBe('xl');
  });

  it('restores a stored text size and ignores an unknown one', () => {
    localStorage.setItem('textScale', 'lg');
    expect(setup().store.textScale()).toBe('lg');
    TestBed.resetTestingModule();
    localStorage.setItem('textScale', 'huge');
    expect(setup().store.textScale()).toBe('md');
  });

  it('reduces theme events and remembers the result', () => {
    const { store, dispatch } = setup();
    dispatch.themeToggled();
    TestBed.tick();
    expect(store.theme()).toBe('light');
    expect(store.isDark()).toBe(false);
    expect(document.documentElement.classList.contains('dark')).toBe(false);
    expect(localStorage.getItem('theme')).toBe('light');

    dispatch.themeSelected('dark');
    TestBed.tick();
    expect(store.isDark()).toBe(true);
  });

  it('keeps <meta name="theme-color"> in sync with the background token', () => {
    const meta = document.createElement('meta');
    meta.name = 'theme-color';
    document.head.append(meta);
    const style = document.createElement('style');
    style.textContent =
      ':root { --background: rgb(1, 2, 3); } .dark { --background: rgb(4, 5, 6); }';
    document.head.append(style);
    try {
      const { dispatch } = setup();
      expect(meta.getAttribute('content')).toBe('rgb(4, 5, 6)');

      dispatch.themeToggled();
      TestBed.tick();
      expect(meta.getAttribute('content')).toBe('rgb(1, 2, 3)');
    } finally {
      meta.remove();
      style.remove();
    }
  });

  it('does not touch the language when only the theme changes', () => {
    const { dispatch } = setup();
    const setActiveLang = vi.spyOn(
      TestBed.inject(TranslocoService),
      'setActiveLang',
    );
    dispatch.themeToggled();
    TestBed.tick();
    expect(setActiveLang).not.toHaveBeenCalled();
  });

  it('switches the theme in one view transition, but not on start', () => {
    const startViewTransition = vi.fn((update: () => void) => {
      update();
    });
    Object.defineProperty(document, 'startViewTransition', {
      configurable: true,
      value: startViewTransition,
    });
    try {
      const { dispatch } = setup();
      expect(startViewTransition).not.toHaveBeenCalled();

      dispatch.themeToggled();
      TestBed.tick();
      expect(startViewTransition).toHaveBeenCalledTimes(1);
      expect(document.documentElement.classList.contains('dark')).toBe(false);
    } finally {
      Reflect.deleteProperty(document, 'startViewTransition');
    }
  });

  it('reduces language events and switches Transloco', () => {
    const { store, dispatch } = setup();
    dispatch.languageToggled();
    TestBed.tick();
    expect(store.language()).toBe('en');
    expect(TestBed.inject(TranslocoService).getActiveLang()).toBe('en');
    expect(localStorage.getItem('lang')).toBe('en');

    dispatch.languageSelected('pl');
    TestBed.tick();
    expect(document.documentElement.lang).toBe('pl');
  });

  it('follows the device in the system theme; the toggle picks a fixed one', () => {
    localStorage.setItem('theme', 'system');
    const { store, dispatch } = setup();
    expect(store.theme()).toBe('system');
    dispatch.systemThemeChanged(true);
    TestBed.tick();
    expect(store.resolvedTheme()).toBe('dark');
    expect(document.documentElement.classList.contains('dark')).toBe(true);
    dispatch.systemThemeChanged(false);
    TestBed.tick();
    expect(store.isDark()).toBe(false);

    dispatch.themeToggled();
    TestBed.tick();
    expect(store.theme()).toBe('dark');
    expect(localStorage.getItem('theme')).toBe('dark');
  });

  it('keeps the e-mail notifications switch in memory only', () => {
    localStorage.setItem('emailNotifications', 'false');
    const { store, dispatch } = setup();
    expect(store.emailNotifications()).toBe(true);
    dispatch.emailNotificationsChanged(false);
    TestBed.tick();
    expect(store.emailNotifications()).toBe(false);
    expect(localStorage.getItem('emailNotifications')).toBeNull();
  });
});
