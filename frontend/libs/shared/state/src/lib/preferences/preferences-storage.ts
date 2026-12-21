import {
  DEFAULT_TEXT_SCALE,
  isLanguage,
  isTextScale,
  isThemePreference,
  type Language,
  languageFromBrowser,
  type ThemePreference,
  type UserPreferences,
} from '@fr-tech/shared/util-models';

/** localStorage keys; `theme` is also read by the inline script in index.html. */
const THEME_STORAGE_KEY = 'theme';
const LANGUAGE_STORAGE_KEY = 'lang';
/** Also read by the inline script in index.html (no reflow after start). */
const TEXT_SCALE_STORAGE_KEY = 'textScale';
/** Written by older versions; removed on start (the e-mail switch is not stored locally). */
const LEGACY_EMAIL_NOTIFICATIONS_KEY = 'emailNotifications';

/** FR-TECH starts dark. */
const DEFAULT_THEME: ThemePreference = 'dark';

/**
 * The user's preferences. Theme, language and text size also live in localStorage
 * (guests have only that); for a signed-in user the server copy wins
 * (PreferencesSync in auth data-access). The e-mail switch exists only for a
 * signed-in user, so it comes from the account and is not stored locally.
 */
export type PreferencesState = UserPreferences;

/** Stored preferences, or the defaults (also when storage is unavailable). */
export function readStoredPreferences(): PreferencesState {
  const theme = readItem(THEME_STORAGE_KEY);
  const language = readItem(LANGUAGE_STORAGE_KEY);
  const textScale = readItem(TEXT_SCALE_STORAGE_KEY);
  return {
    theme: isThemePreference(theme) ? theme : DEFAULT_THEME,
    language: isLanguage(language) ? language : browserLanguage(),
    emailNotifications: true,
    textScale: isTextScale(textScale) ? textScale : DEFAULT_TEXT_SCALE,
  };
}

/** The language the browser asks for (the first visit has no other source). */
function browserLanguage(): Language {
  const nav = globalThis.navigator;
  return languageFromBrowser(
    nav?.languages ?? (nav?.language ? [nav.language] : undefined),
  );
}

/**
 * Stores the settings. The language is stored only once it is a choice: when
 * one is already stored, or when it differs from what the browser asks for.
 * Otherwise a first visit would pin the browser's language as a manual pick.
 */
export function storePreferences(
  state: Pick<PreferencesState, 'theme' | 'language' | 'textScale'>,
): void {
  try {
    localStorage.setItem(THEME_STORAGE_KEY, state.theme);
    if (
      isLanguage(readItem(LANGUAGE_STORAGE_KEY)) ||
      state.language !== browserLanguage()
    ) {
      localStorage.setItem(LANGUAGE_STORAGE_KEY, state.language);
    }
    localStorage.setItem(TEXT_SCALE_STORAGE_KEY, state.textScale);
    localStorage.removeItem(LEGACY_EMAIL_NOTIFICATIONS_KEY);
  } catch {
    // Private mode etc.: the choice is just not remembered.
  }
}

function readItem(key: string): string | null {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}
