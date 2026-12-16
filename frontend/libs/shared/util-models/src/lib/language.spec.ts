import { isLanguage, languageFromBrowser } from './language';

describe('isLanguage', () => {
  it('accepts only supported languages', () => {
    expect(isLanguage('pl')).toBe(true);
    expect(isLanguage('en')).toBe(true);
    expect(isLanguage('de')).toBe(false);
    expect(isLanguage(null)).toBe(false);
  });
});

describe('languageFromBrowser', () => {
  it('gives Polish for a Polish browser and English for the rest', () => {
    expect(languageFromBrowser(['pl-PL'])).toBe('pl');
    expect(languageFromBrowser(['pl'])).toBe('pl');
    expect(languageFromBrowser(['en-US'])).toBe('en');
    expect(languageFromBrowser(['de-DE', 'pl-PL'])).toBe('en');
  });

  it('uses the first language the browser prefers', () => {
    expect(languageFromBrowser(['pl-PL', 'en-US'])).toBe('pl');
    expect(languageFromBrowser(['', 'en-GB'])).toBe('en');
  });

  it('falls back to Polish when the browser says nothing', () => {
    expect(languageFromBrowser(undefined)).toBe('pl');
    expect(languageFromBrowser([])).toBe('pl');
  });
});
