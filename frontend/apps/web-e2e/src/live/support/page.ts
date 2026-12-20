import { type Browser, type BrowserContext, type Page } from '@playwright/test';
import { BASE, type Lang, type Theme } from './env';

/** A visitor who accepted cookies, with the language and theme the cell needs (the app reads them from storage). */
export async function newVisitor(
  browser: Browser,
  lang: Lang,
  theme: Theme,
  width = 1280,
): Promise<BrowserContext> {
  const context = await browser.newContext({
    baseURL: BASE,
    locale: lang === 'pl' ? 'pl-PL' : 'en-GB',
    viewport: { width, height: 900 },
    serviceWorkers: 'block',
    reducedMotion: 'no-preference',
    colorScheme: theme,
  });
  await context.addInitScript(
    ([l, t]) => {
      try {
        if (!localStorage.getItem('lang'))
          localStorage.setItem('lang', String(l));
        if (!localStorage.getItem('theme'))
          localStorage.setItem('theme', String(t));
        localStorage.setItem(
          'cookie-consent',
          JSON.stringify({
            version: 1,
            functional: true,
            decidedAt: new Date().toISOString(),
          }),
        );
      } catch {
        /* storage not available on about:blank */
      }
    },
    [lang, theme],
  );
  return context;
}

const isDark = (page: Page) =>
  page.evaluate(() => document.documentElement.classList.contains('dark'));

export async function setTheme(page: Page, theme: Theme): Promise<void> {
  if ((await isDark(page)) === (theme === 'dark')) return;
  await page
    .getByRole('button', { name: /tryb|theme|mode/i })
    .first()
    .click();
  await page.waitForTimeout(250);
  if ((await isDark(page)) !== (theme === 'dark')) {
    throw new Error(`theme did not switch to ${theme}`);
  }
}

export async function setLanguage(page: Page, lang: Lang): Promise<void> {
  const current = () =>
    page.evaluate(() =>
      document.documentElement.lang.toLowerCase().slice(0, 2),
    );
  if ((await current()) === lang) return;
  await page
    .getByRole('button', { name: /język|language/i })
    .first()
    .click();
  await page.waitForTimeout(400);
  if ((await current()) !== lang)
    throw new Error(`language did not switch to ${lang}`);
}
