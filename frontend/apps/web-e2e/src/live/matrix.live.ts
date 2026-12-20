import { type BrowserContext, type Page, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { cellOk, measureCell } from './support/checks';
import { EVIDENCE, type Lang, THEMES, type Theme, WIDTHS } from './support/env';
import { shootMockup } from './support/mockup';
import { newVisitor, setLanguage, setTheme } from './support/page';
import { type CellRecord, type LiveState } from './support/types';
import { STATES } from './states';

/** Chained states (`session`) continue in the browser session left by the previous state of the chain. */
const sessions = new Map<
  string,
  { context: BrowserContext; page: Page; errors: string[] }
>();

const only = process.env['LIVE_ONLY']?.split(',').filter(Boolean);
const shots = path.join(EVIDENCE, 'zrzuty');
const cellsDir = path.join(EVIDENCE, 'cells');

const words = (s: string) =>
  new Set(
    s
      .toLowerCase()
      .split(/[^\p{L}\p{N}]+/u)
      .filter((w) => w.length > 2),
  );
const jaccard = (a: string, b: string) => {
  const x = words(a);
  const y = words(b);
  if (!x.size || !y.size) return 0;
  let n = 0;
  x.forEach((w) => y.has(w) && n++);
  return n / (x.size + y.size - n);
};

const consoleNoise =
  /Failed to load resource: the server responded with a status of (4\d\d)/;

function watch(page: Page, errors: string[]): void {
  page.on('console', (m) => {
    if (m.type() === 'error' && !consoleNoise.test(m.text()))
      errors.push(m.text().slice(0, 200));
  });
  page.on('pageerror', (e) =>
    errors.push(`pageerror: ${e.message.slice(0, 200)}`),
  );
  page.on('requestfailed', (r) => {
    if (/\.(js|mjs)(\?|$)/.test(r.url()))
      errors.push(`module load failed: ${r.url()}`);
  });
  page.on('response', (r) => {
    if (r.status() >= 400 && /\.(js|mjs)(\?|$)/.test(r.url()))
      errors.push(`module ${r.status()}: ${r.url()}`);
  });
}

async function recordCell(
  state: LiveState,
  page: Page,
  browserRef: import('@playwright/test').Browser,
  lang: Lang,
  theme: Theme,
  width: number,
  errors: string[],
): Promise<CellRecord> {
  await page.setViewportSize({ width, height: 900 });
  const name = `${state.id}_${theme}_${lang}_${width}`;
  const shot = path.join(shots, `${name}.png`);
  const mshot = path.join(shots, `${name}_makieta.png`);
  const base: CellRecord = {
    state: state.id,
    title: state.title,
    kind: state.kind,
    theme,
    lang,
    width,
    status: 'nieudane',
  };
  try {
    const checks = await measureCell(
      page,
      lang,
      theme,
      errors.filter(
        (e) => !(state.kind === 'L-sieć' && /ERR_CONNECTION_FAILED/.test(e)),
      ),
    );
    errors.length = 0;
    await page.screenshot({ path: shot, fullPage: true });
    const mock = await shootMockup(
      browserRef,
      state.id,
      lang,
      theme,
      width,
      mshot,
      state.mockup,
    );
    const appText = await page.evaluate(
      () =>
        (
          (document.querySelector('[role="dialog"]') ??
            document.querySelector('main') ??
            document.body) as HTMLElement
        ).innerText,
    );
    const similarity = Math.round(jaccard(appText, mock.text) * 100) / 100;
    return {
      ...base,
      checks,
      screenshot: path.relative(EVIDENCE, shot),
      mockupScreenshot: path.relative(EVIDENCE, mshot),
      heading: { app: checks.h1Text, mockup: mock.heading },
      textSimilarity: similarity,
      status: !cellOk(checks)
        ? 'nieudane'
        : similarity < 0.45
          ? 'do decyzji'
          : 'zgodne',
      note:
        similarity < 0.45 ? 'tekst aplikacji różni się od makiety' : undefined,
    };
  } catch (e) {
    return {
      ...base,
      note: String(e instanceof Error ? e.message : e).split('\n')[0],
    };
  }
}

for (const state of STATES.filter((s) => !only || only.includes(s.id))) {
  test(`matrix ${state.id}`, async ({ browser }) => {
    test.setTimeout(900_000);
    fs.mkdirSync(shots, { recursive: true });
    fs.mkdirSync(cellsDir, { recursive: true });
    const cells: CellRecord[] = [];
    const save = () =>
      fs.writeFileSync(
        path.join(cellsDir, `${state.id}.json`),
        JSON.stringify(cells, null, 1),
      );
    if (state.kind === 'Z') {
      for (const lang of ['pl', 'en'] as const)
        for (const theme of THEMES)
          for (const width of WIDTHS)
            cells.push({
              state: state.id,
              title: state.title,
              kind: 'Z',
              theme,
              lang,
              width,
              status: 'Z',
              note: 'ekran Google, poza 1:1',
            });
      save();
      return;
    }
    let shared:
      | {
          context: Awaited<ReturnType<typeof newVisitor>>;
          page: Page;
          errors: string[];
        }
      | undefined = state.session ? sessions.get(state.session) : undefined;
    let first = true;
    for (const lang of ['pl', 'en'] as const) {
      const reuse = (state.once || state.session) && shared;
      const needReach = !reuse || (first && !!state.session);
      const first0 = first;
      first = false;
      const context = reuse
        ? shared!.context
        : await newVisitor(browser, lang, 'light');
      const page = reuse ? shared!.page : await context.newPage();
      const errors = reuse ? shared!.errors : [];
      if (!reuse) {
        watch(page, errors);
        shared = { context, page, errors };
      }
      if (reuse && first0 && state.session) {
        await setLanguage(page, 'pl');
        await setTheme(page, 'light');
      }
      if (needReach) {
        try {
          await state.reach({ browser, context, page, lang });
        } catch (e) {
          const note = `reach failed: ${String(e instanceof Error ? e.message : e).split('\n')[0]}`;
          for (const theme of THEMES)
            for (const width of WIDTHS)
              cells.push({
                state: state.id,
                title: state.title,
                kind: state.kind,
                theme,
                lang,
                width,
                status: 'nieudane',
                note,
              });
          await context.close();
          shared = undefined;
          if (state.session) sessions.delete(state.session);
          continue;
        }
      }
      const order: Theme[] =
        lang === 'pl' ? ['light', 'dark'] : ['dark', 'light'];
      const apply = async (theme: Theme) => {
        const stale = await page.evaluate(
          ([l, d]) =>
            document.documentElement.lang.toLowerCase().slice(0, 2) !== l ||
            document.documentElement.classList.contains('dark') !== d,
          [lang, theme === 'dark'] as const,
        );
        if (!stale) return;
        // A modal blocks the toggles: close it, switch, and let the state bring it back.
        if (state.reopen) {
          await page.keyboard.press('Escape');
          await page.waitForTimeout(500);
        }
        await setLanguage(page, lang);
        await setTheme(page, theme);
        if (state.reopen) await state.reopen({ browser, context, page, lang });
      };
      for (const theme of order) {
        await apply(theme);
        for (const width of WIDTHS)
          cells.push(
            await recordCell(state, page, browser, lang, theme, width, errors),
          );
      }
      if (!state.once && !state.session) {
        await context.close();
        shared = undefined;
      }
      save();
    }
    if (shared && state.session && !state.endSession) {
      sessions.set(state.session, shared);
    } else if (shared) {
      await shared.context.close();
      if (state.session) sessions.delete(state.session);
    }
    save();
  });
}
