/** Languages of the UI. */
export type Language = 'pl' | 'en';

export const LANGUAGES: readonly Language[] = ['pl', 'en'];
export const DEFAULT_LANGUAGE: Language = 'pl';

export function isLanguage(value: unknown): value is Language {
  return value === 'pl' || value === 'en';
}

/**
 * The language for a first visit: a Polish browser gets Polish, every other
 * one English. `tags` are the browser's preferred languages, best first.
 * The inline script in index.html applies the same rule (keep them equal).
 */
export function languageFromBrowser(
  tags: readonly string[] | undefined,
): Language {
  const first = tags?.find((tag) => tag.trim() !== '');
  if (first === undefined) return DEFAULT_LANGUAGE;
  return first.trim().toLowerCase().split('-')[0] === 'pl' ? 'pl' : 'en';
}
