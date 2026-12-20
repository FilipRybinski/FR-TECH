import AxeBuilder from '@axe-core/playwright';
import { type Page } from '@playwright/test';
import { type Lang, type Theme } from './env';

export interface CellChecks {
  noHorizontalScroll: boolean;
  singleH1: boolean;
  h1Text: string;
  h1Language: boolean;
  htmlLang: boolean;
  theme: boolean;
  reducedMotionLive: boolean;
  reducedMotionNoAnimations: boolean;
  focusVisible: boolean;
  axe: boolean;
  axeViolations: string[];
  noConsoleErrors: boolean;
  consoleErrors: string[];
}

const POLISH =
  /[ąćęłńóśźż]|\b(nie|się|jest|dla|konto|hasło|kod|link|zaloguj|wróć|przejdź|adres)\b/i;
const ENGLISH =
  /\b(the|your|you|is|and|account|password|code|sign|back|go|address|link|not)\b/i;

/** Heuristic language of a heading: true when the text does not look like the other language. */
export function textMatchesLanguage(text: string, lang: Lang): boolean {
  const pl = POLISH.test(text);
  const en = ENGLISH.test(text) && !/[ąćęłńóśźż]/i.test(text);
  return lang === 'pl' ? pl || !en : !pl || en;
}

/** Waits until route changes and rendering settle (language is measured only afterwards). */
export async function settle(page: Page): Promise<void> {
  await page
    .locator('#splash')
    .waitFor({ state: 'detached', timeout: 10_000 })
    .catch(() => undefined);
  await page
    .waitForLoadState('networkidle', { timeout: 4000 })
    .catch(() => undefined);
  await page.waitForTimeout(400);
}

export async function measureCell(
  page: Page,
  lang: Lang,
  theme: Theme,
  consoleErrors: readonly string[],
): Promise<CellChecks> {
  await settle(page);
  const dom = await page.evaluate(() => {
    const doc = document.documentElement;
    const h1s = [...document.querySelectorAll('h1')].filter(
      (h) =>
        (h as HTMLElement).offsetParent !== null ||
        getComputedStyle(h).position === 'fixed',
    );
    return {
      scrollW: Math.max(doc.scrollWidth, document.body.scrollWidth),
      clientW: doc.clientWidth,
      h1Count: h1s.length,
      h1Text: (h1s[0]?.textContent ?? '').replace(/\s+/g, ' ').trim(),
      lang: doc.lang,
      dark: doc.classList.contains('dark') || doc.dataset['theme'] === 'dark',
      darkScheme: getComputedStyle(doc).colorScheme,
    };
  });
  const reduce = async (value: 'reduce' | 'no-preference') => {
    await page.emulateMedia({ reducedMotion: value });
    return page.evaluate(
      () => matchMedia('(prefers-reduced-motion: reduce)').matches,
    );
  };
  const reduced = await reduce('reduce');
  await page.waitForTimeout(100);
  const running = await page.evaluate(
    () =>
      document.getAnimations().filter((a) => {
        const t = a.effect?.getComputedTiming();
        return (
          a.playState === 'running' &&
          t &&
          Number(t.duration) > 50 &&
          t.iterations !== Infinity
        );
      }).length,
  );
  const normal = await reduce('no-preference');
  await page.evaluate(() => {
    // Move the sequential focus starting point to the top of the page, so Tab lands on the first focusable element.
    // An open dialog traps focus (and closes when it is lost): start inside it.
    const host = document.querySelector('[role="dialog"]') ?? document.body;
    const anchor = document.createElement('span');
    anchor.tabIndex = -1;
    host.prepend(anchor);
    anchor.focus();
    anchor.remove();
    window.scrollTo(0, 0);
  });
  await page.keyboard.press('Tab');
  await page.waitForTimeout(350);
  const focusVisible = await page.evaluate(() => {
    const el = document.activeElement;
    if (!el || el === document.body) return false;
    const s = getComputedStyle(el);
    const outline = s.outlineStyle !== 'none' && parseFloat(s.outlineWidth) > 0;
    // A ring is a shadow layer with spread; the empty default layers (transparent, no spread) do not count.
    const layers =
      s.boxShadow.match(
        /(?:rgba?|oklab|oklch|color|hsla?|lab|lch)\([^)]*\)\s+-?[\d.]+px\s+-?[\d.]+px\s+[\d.]+px\s+[\d.]+px/g,
      ) ?? [];
    const ring = layers.some(
      (l) =>
        !/^rgba\(0, 0, 0, 0\)/.test(l) &&
        parseFloat(l.split(/\s+/).pop() ?? '0') >= 1,
    );
    const r = el.getBoundingClientRect();
    const shownSkipLink =
      el.tagName === 'A' &&
      r.width > 40 &&
      r.height > 16 &&
      s.clip === 'auto' &&
      s.position !== 'static';
    return outline || ring || shownSkipLink;
  });
  const axe = await new AxeBuilder({ page }).analyze();
  const bad = axe.violations.filter(
    (v) => v.impact === 'serious' || v.impact === 'critical',
  );
  const h1Language = textMatchesLanguage(dom.h1Text, lang);
  return {
    noHorizontalScroll: dom.scrollW <= dom.clientW + 1,
    singleH1: dom.h1Count === 1,
    h1Text: dom.h1Text,
    h1Language,
    htmlLang: dom.lang.toLowerCase().startsWith(lang),
    theme:
      theme === 'dark'
        ? dom.dark || dom.darkScheme.includes('dark')
        : !dom.dark,
    reducedMotionLive: reduced && !normal,
    reducedMotionNoAnimations: running === 0,
    focusVisible,
    axe: bad.length === 0,
    axeViolations: bad.map((v) => `${v.id}:${v.impact}:${v.nodes.length}`),
    noConsoleErrors: consoleErrors.length === 0,
    consoleErrors: [...consoleErrors],
  };
}

export const cellOk = (c: CellChecks): boolean =>
  c.noHorizontalScroll &&
  c.singleH1 &&
  c.h1Language &&
  c.htmlLang &&
  c.theme &&
  c.reducedMotionLive &&
  c.reducedMotionNoAnimations &&
  c.focusVisible &&
  c.axe &&
  c.noConsoleErrors;
