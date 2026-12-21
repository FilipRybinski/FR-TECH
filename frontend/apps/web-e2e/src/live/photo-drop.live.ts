import AxeBuilder from '@axe-core/playwright';
import {
  type Browser,
  type BrowserContext,
  expect,
  type Page,
  test,
} from '@playwright/test';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { signInContext } from './support/accounts';
import { type Lang, MOCKUP_PHOTOS, type Theme, WIDTHS } from './support/env';
import { newVisitor, setLanguage, setTheme } from './support/page';
import {
  EVENT_ID,
  FAKE_SESSION,
  guestFiles,
  label,
  mockGuest,
  mockOwner,
  type OwnerScene,
} from './support/photo-drop-fixtures';
import { poolPlain } from './support/pool';

/**
 * Visual acceptance of the photo drop module against the accepted mockup: 21 scenes x PL/EN x light/dark x 320/768/1280.
 * Each cell: a screenshot of the app and of the same mockup scene, measures (horizontal scroll, overlapping or clipped
 * actions, touch targets, language and theme really set, no image requests in closed/denied), the visible texts of both.
 */

const OUT = process.env['PHOTO_OUT'] ?? MOCKUP_PHOTOS.out;
const only = process.env['LIVE_ONLY']?.split(',').filter(Boolean);
const LANGS: Lang[] = ['pl', 'en'];
const THEMES: Theme[] = ['light', 'dark'];

interface Cell {
  scene: string;
  mockupKey: string;
  scrollW: number;
  viewW: number;
  hScroll: boolean;
  lang: string;
  theme: string;
  langOk: boolean;
  themeOk: boolean;
  imageRequests: number;
  overflowers: string[];
  overlaps: string[];
  offscreen: string[];
  clipped: string[];
  smallTargets: string[];
  axe: string[];
  h1: string[];
  appTexts: string[];
  mockTexts: string[];
  missingInApp: string[];
  extraInApp: string[];
}

const TEXT_SELECTOR =
  'h1,h2,h3,button,a[href],label,legend,th,summary,[role=status],[role=alert],caption,li > strong,p';

/** In-page measures of the app (runs in the page; the argument is the width of the screen). */
function measureInPage(narrow: boolean) {
  const vw = window.innerWidth;
  const doc = document.documentElement;
  const visible = (el: Element): boolean => {
    const r = el.getBoundingClientRect();
    const cs = getComputedStyle(el);
    return (
      r.width > 0 &&
      r.height > 0 &&
      cs.visibility !== 'hidden' &&
      cs.display !== 'none' &&
      cs.opacity !== '0'
    );
  };
  const name = (el: Element): string => {
    const h = el as HTMLElement;
    const t =
      h.getAttribute('aria-label') ||
      h.innerText ||
      h.getAttribute('title') ||
      h.getAttribute('placeholder') ||
      `${el.tagName}:${(h.className?.toString() ?? '').slice(0, 50)}|${h.parentElement?.tagName}.${(h.parentElement?.className?.toString() ?? '').slice(0, 30)}`;
    return `${el.tagName.toLowerCase()}[${t.replace(/\s+/g, ' ').trim().slice(0, 40)}]`;
  };
  const modal = document.querySelector('dialog[open]');
  // the panel shell (sidebar, top bar) belongs to the dashboard: only the page itself is measured
  const scope: ParentNode =
    document.querySelector('aside') && document.querySelector('main')
      ? (document.querySelector('main') as HTMLElement)
      : document.body;
  const interactive = [
    ...scope.querySelectorAll(
      'a[href],button,input:not([type=hidden]),select,textarea,summary,[role=button],[role=checkbox],[role=radio],[role=switch]',
    ),
  ].filter((el) => {
    if (!visible(el)) return false;
    const r = el.getBoundingClientRect();
    if (r.right <= 0 || r.bottom <= 0) return false;
    if (modal && !modal.contains(el)) return false;
    // the content of a closed <details> is not rendered for the user
    const det = el.closest('details');
    if (det && !det.open && !el.closest('summary')) return false;
    if (/skip|pomi/i.test((el as HTMLElement).innerText || '') && r.top < 0)
      return false;
    // an input hidden for a custom control (sr-only) is not a target of its own
    const cs = getComputedStyle(el);
    if (cs.position === 'absolute' && r.width <= 2 && r.height <= 2)
      return false;
    return true;
  });
  const out = {
    scrollW: Math.max(doc.scrollWidth, document.body.scrollWidth),
    viewW: vw,
    lang: doc.lang,
    dark: doc.classList.contains('dark'),
    h1: [...document.querySelectorAll('h1')]
      .filter(visible)
      .map((h) => (h as HTMLElement).innerText.trim()),
    overflowers: [] as string[],
    overlaps: [] as string[],
    offscreen: [] as string[],
    clipped: [] as string[],
    smallTargets: [] as string[],
    texts: [] as string[],
  };
  if (out.scrollW > vw + 1) {
    for (const el of document.querySelectorAll('body *')) {
      const r = el.getBoundingClientRect();
      if (r.right > vw + 1 && visible(el) && out.overflowers.length < 8)
        out.overflowers.push(`${name(el)} right=${Math.round(r.right)}`);
    }
  }
  // actions outside the screen, unless a scroll container (table wrapper) holds them
  const scrollParent = (el: Element): boolean => {
    for (
      let p = el.parentElement;
      p && p !== document.body;
      p = p.parentElement
    ) {
      const o = getComputedStyle(p).overflowX;
      if ((o === 'auto' || o === 'scroll') && p.scrollWidth > p.clientWidth)
        return true;
    }
    return false;
  };
  for (const el of interactive) {
    const r = el.getBoundingClientRect();
    if ((r.left < -1 || r.right > vw + 1) && !scrollParent(el))
      out.offscreen.push(
        `${name(el)} ${Math.round(r.left)}..${Math.round(r.right)}`,
      );
  }
  // overlapping actions (not nested, not a checkbox laid over its tile)
  for (let i = 0; i < interactive.length; i++) {
    for (let j = i + 1; j < interactive.length; j++) {
      const a = interactive[i];
      const b = interactive[j];
      if (a.contains(b) || b.contains(a)) continue;
      const la = a.closest('label');
      if (la && la.contains(b)) continue;
      const lb = b.closest('label');
      if (lb && lb.contains(a)) continue;
      const ra = a.getBoundingClientRect();
      const rb = b.getBoundingClientRect();
      const w = Math.min(ra.right, rb.right) - Math.max(ra.left, rb.left);
      const h = Math.min(ra.bottom, rb.bottom) - Math.max(ra.top, rb.top);
      if (w > 3 && h > 3) {
        const checkbox = (e: Element) =>
          (e as HTMLInputElement).type === 'checkbox' ||
          e.getAttribute('role') === 'checkbox';
        if (checkbox(a) || checkbox(b)) continue;
        out.overlaps.push(
          `${name(a)} x ${name(b)} ${Math.round(w)}x${Math.round(h)}`,
        );
      }
    }
  }
  for (const el of interactive) {
    const h = el as HTMLElement;
    const cs = getComputedStyle(h);
    const clipX =
      h.scrollWidth > h.clientWidth + 1 && cs.overflowX !== 'visible';
    const clipY =
      h.scrollHeight > h.clientHeight + 1 &&
      cs.overflowY !== 'visible' &&
      el.tagName !== 'INPUT' &&
      el.tagName !== 'SELECT';
    // a text field scrolls its long value by itself (a link, a code): not a clipped action
    const ellipsis =
      cs.textOverflow === 'ellipsis' ||
      (el.tagName === 'INPUT' &&
        !clipY &&
        !(el as HTMLInputElement).type.match(/checkbox|radio/));
    if ((clipX || clipY) && !ellipsis) out.clipped.push(name(el));
  }
  if (narrow) {
    for (const el of interactive) {
      const r = el.getBoundingClientRect();
      const inline =
        el.tagName === 'A' &&
        !!el.closest('p, li, span, small') &&
        getComputedStyle(el).display === 'inline';
      if (inline) continue;
      // a checkbox/radio takes its target from the label around it
      let box = r;
      const input = el as HTMLInputElement;
      if (input.type === 'checkbox' || input.type === 'radio') {
        const l = el.closest('label');
        if (l) box = l.getBoundingClientRect();
      }
      // the hit area of a switch is its ::after layer
      const after = getComputedStyle(el, '::after');
      if (after.position === 'absolute') {
        const aw = parseFloat(after.width);
        const ah = parseFloat(after.height);
        if (aw > box.width && ah > box.height) box = new DOMRect(0, 0, aw, ah);
      }
      if (box.width < 44 - 0.5 || box.height < 44 - 0.5)
        out.smallTargets.push(
          `${name(el)} ${Math.round(box.width)}x${Math.round(box.height)}`,
        );
    }
  }
  return out;
}

/** Visible texts of a root (headings, actions, labels, statuses) for the app-vs-mockup comparison. */
function textsOf(rootSelector: string): string[] {
  const root = document.querySelector(rootSelector);
  if (!root) return [];
  const seen = new Set<string>();
  const sel =
    'h1,h2,h3,button,a[href],label,legend,th,summary,[role=status],[role=alert],caption,p,small,.tag,[aria-label]';
  for (const el of root.querySelectorAll(sel)) {
    const h = el as HTMLElement;
    const r = h.getBoundingClientRect();
    if (r.width === 0 || r.height === 0) continue;
    const parts = [h.innerText, h.getAttribute('aria-label')].filter(Boolean);
    for (const p of parts) {
      const t = (p as string).replace(/\s+/g, ' ').trim();
      if (t && t.length < 160) seen.add(t);
    }
  }
  return [...seen];
}

const norm = (s: string) =>
  s
    .toLowerCase()
    .replace(/[\s\u00a0]+/g, ' ')
    .replace(/[….]+$/, '')
    .trim();

async function shootMockup(
  page: Page,
  key: string,
  lang: Lang,
  theme: Theme,
  width: number,
  file: string,
): Promise<string[]> {
  // `s` and `scenario` are globals of the mockup page, so they are reached with an expression string.
  await page.evaluate(
    `(() => { s.lang = ${JSON.stringify(lang)}; s.theme = ${JSON.stringify(theme)}; s.width = ${width}; scenario(${JSON.stringify(key)}); })()`,
  );
  await page.waitForTimeout(120);
  const device = page.locator('#device');
  await device.screenshot({ path: file });
  return page.evaluate(textsOf, '#device');
}

const MOCKUP_SCENE: Record<string, string> = {
  events: 'events',
  gallery: 'gallery',
  loading: 'loading',
  error: 'error',
  empty: 'empty',
  select: 'select',
  viewer: 'viewer',
  closed: 'closed',
  denied: 'denied',
  share: 'share',
  idle: 'idle',
  pin: 'pin',
  uploading: 'uploading',
  offline: 'offline',
  failed: 'failed',
  done: 'done',
  guestclosed: 'guestclosed',
  'wizard-start': 'wizard:start',
  'wizard-cloud': 'wizard:cloud',
  'wizard-rules': 'wizard:rules',
  'wizard-done': 'wizard:done',
};

interface Ctx {
  lang: Lang;
  theme: Theme;
  width: number;
  signed: BrowserContext;
  /** A new anonymous visitor (the guest queue lives in storage, so every guest scene starts clean). */
  anon: () => Promise<BrowserContext>;
  files: string[];
}

type Scene = {
  key: string;
  /** Opens the scene in a new page; returns the page and a cleanup. */
  open: (c: Ctx) => Promise<Page>;
  closedOrDenied?: boolean;
};

const owner =
  (scene: OwnerScene, path: (id: string) => string): Scene['open'] =>
  async (c) => {
    const page = await c.signed.newPage();
    await mockOwner(page, scene);
    await page.goto(path(EVENT_ID));
    return page;
  };

const imageName =
  /^(Otwórz podgląd|Open preview|Zaznacz lub odznacz|Select or deselect)/;

async function ready(page: Page, ms = 700) {
  await page
    .waitForFunction(
      () => {
        const splash = document.getElementById('splash');
        return (
          !splash ||
          splash.classList.contains('splash-hidden') ||
          getComputedStyle(splash).display === 'none'
        );
      },
      undefined,
      { timeout: 30_000 },
    )
    .catch(() => undefined);
  await page
    .waitForLoadState('networkidle', { timeout: 5000 })
    .catch(() => undefined);
  await page
    .locator('h1')
    .first()
    .waitFor({ state: 'visible', timeout: 15_000 })
    .catch(() => undefined);
  await page.waitForTimeout(ms);
}

async function guestPage(
  c: Ctx,
  options: { pin?: boolean; closed?: boolean } = {},
) {
  const context = await c.anon();
  const page = await context.newPage();
  await mockGuest(page, options);
  return page;
}

/** Holds PUTs of the fake session: the first `pass` ones succeed, then `hold` stalls, `fail` answers 403. */
async function sessionBehavior(
  page: Page,
  pass: number,
  then: 'hold' | 'fail' | 'pass',
) {
  let n = 0;
  await page.route(`**${FAKE_SESSION}`, (route) => {
    n += 1;
    if (n <= pass || then === 'pass')
      return route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: '{}',
      });
    if (then === 'fail')
      return route.fulfill({ status: n === pass + 1 ? 403 : 200, body: '{}' });
    return new Promise<void>(() => undefined);
  });
}

async function wizardTo(c: Ctx, step: 'start' | 'cloud' | 'rules' | 'done') {
  const page = await c.signed.newPage();
  await mockOwner(page, 'events');
  await page.goto('/app/photo-drop/new');
  await ready(page, 300);
  if (step === 'start') return page;
  await page
    .getByLabel(label(c.lang, 'wizard.event.name'))
    .first()
    .fill('Weekend nad jeziorem');
  await page
    .getByRole('button', { name: label(c.lang, 'wizard.event.next') })
    .click();
  const connect = label(c.lang, 'wizard.cloud.connect').replace(
    '{{ provider }}',
    '',
  );
  await page
    .getByRole('button', { name: new RegExp(connect.trim()) })
    .first()
    .click();
  await page
    .getByRole('button', { name: label(c.lang, 'wizard.cloud.folderSave') })
    .waitFor();
  if (step === 'cloud') return page;
  await page
    .getByRole('button', { name: label(c.lang, 'wizard.cloud.folderSave') })
    .click();
  await page
    .getByRole('button', { name: label(c.lang, 'wizard.cloud.testRun') })
    .click();
  const next = page.getByRole('button', {
    name: label(c.lang, 'wizard.cloud.next'),
  });
  await expect(next).toBeEnabled({ timeout: 15_000 });
  await next.click();
  await page
    .getByRole('button', { name: label(c.lang, 'wizard.rules.create') })
    .waitFor();
  if (step === 'rules') return page;
  await page
    .getByRole('button', { name: label(c.lang, 'wizard.rules.create') })
    .click();
  await page
    .getByRole('heading', { name: label(c.lang, 'wizard.done.title') })
    .waitFor();
  return page;
}

const SCENES: Scene[] = [
  { key: 'events', open: owner('events', () => '/app/photo-drop') },
  { key: 'gallery', open: owner('gallery', (id) => `/app/photo-drop/${id}`) },
  { key: 'loading', open: owner('loading', (id) => `/app/photo-drop/${id}`) },
  { key: 'error', open: owner('error', (id) => `/app/photo-drop/${id}`) },
  { key: 'empty', open: owner('empty', (id) => `/app/photo-drop/${id}`) },
  {
    key: 'select',
    open: async (c) => {
      const page = await owner('gallery', (id) => `/app/photo-drop/${id}`)(c);
      await page
        .getByRole('button', {
          name: label(c.lang, 'gallery.select'),
          exact: true,
        })
        .click();
      await page.getByRole('checkbox').nth(0).check({ force: true });
      await page.getByRole('checkbox').nth(1).check({ force: true });
      return page;
    },
  },
  {
    key: 'viewer',
    open: async (c) => {
      const page = await owner('gallery', (id) => `/app/photo-drop/${id}`)(c);
      await page.getByRole('button', { name: imageName }).first().click();
      await page.locator('dialog[open]').waitFor();
      return page;
    },
  },
  {
    key: 'closed',
    open: owner('closed', (id) => `/app/photo-drop/${id}`),
    closedOrDenied: true,
  },
  {
    key: 'denied',
    open: owner('denied', (id) => `/app/photo-drop/${id}`),
    closedOrDenied: true,
  },
  { key: 'share', open: owner('share', (id) => `/app/photo-drop/${id}/share`) },
  {
    key: 'idle',
    open: async (c) => {
      const page = await guestPage(c);
      await page.goto('/e/WESELE24');
      return page;
    },
  },
  {
    key: 'pin',
    open: async (c) => {
      const page = await guestPage(c, { pin: true });
      await page.goto('/e/WESELE24');
      return page;
    },
  },
  {
    key: 'uploading',
    open: async (c) => {
      const page = await guestPage(c);
      await sessionBehavior(page, 1, 'hold');
      await page.goto('/e/WESELE24');
      await ready(page, 300);
      await page.locator('input[type=file]').setInputFiles(c.files);
      await page.waitForTimeout(600);
      return page;
    },
  },
  {
    key: 'offline',
    open: async (c) => {
      const page = await guestPage(c);
      await sessionBehavior(page, 1, 'hold');
      await page.goto('/e/WESELE24');
      await ready(page, 300);
      await page.locator('input[type=file]').setInputFiles(c.files);
      await page.waitForTimeout(600);
      await page.context().setOffline(true);
      await page.waitForTimeout(600);
      return page;
    },
  },
  {
    key: 'failed',
    open: async (c) => {
      const page = await guestPage(c);
      await sessionBehavior(page, 1, 'fail');
      await page.goto('/e/WESELE24');
      await ready(page, 300);
      await page.locator('input[type=file]').setInputFiles(c.files);
      await page.waitForTimeout(1500);
      return page;
    },
  },
  {
    key: 'done',
    open: async (c) => {
      const page = await guestPage(c);
      await sessionBehavior(page, 99, 'pass');
      await page.goto('/e/WESELE24');
      await ready(page, 300);
      await page.locator('input[type=file]').setInputFiles(c.files);
      await page.waitForTimeout(1500);
      return page;
    },
  },
  {
    key: 'guestclosed',
    open: async (c) => {
      const page = await guestPage(c, { closed: true });
      await page.goto('/e/WESELE24');
      return page;
    },
  },
  { key: 'wizard-start', open: (c) => wizardTo(c, 'start') },
  { key: 'wizard-cloud', open: (c) => wizardTo(c, 'cloud') },
  { key: 'wizard-rules', open: (c) => wizardTo(c, 'rules') },
  { key: 'wizard-done', open: (c) => wizardTo(c, 'done') },
];

async function assertSettings(page: Page, lang: Lang, theme: Theme) {
  const get = () =>
    page.evaluate(() => ({
      lang: document.documentElement.lang.toLowerCase().slice(0, 2),
      dark: document.documentElement.classList.contains('dark'),
    }));
  let s = await get();
  if (s.lang !== lang) await setLanguage(page, lang).catch(() => undefined);
  if ((s.dark ? 'dark' : 'light') !== theme)
    await setTheme(page, theme).catch(() => undefined);
  s = await get();
  return {
    langOk: s.lang === lang,
    themeOk: (s.dark ? 'dark' : 'light') === theme,
    lang: s.lang,
    theme: s.dark ? 'dark' : 'light',
  };
}

async function runVariant(
  browser: Browser,
  lang: Lang,
  theme: Theme,
  width: number,
) {
  const tag = `${lang}-${theme}-${width}`;
  const dir = path.join(OUT, 'zrzuty');
  fs.mkdirSync(dir, { recursive: true });
  const account = await poolPlain('plain', 'plain');
  const signed = await newVisitor(browser, lang, theme, width);
  await signInContext(signed, account);
  const anons: BrowserContext[] = [];
  const anon = async () => {
    const c = await newVisitor(browser, lang, theme, width);
    anons.push(c);
    return c;
  };
  const files = guestFiles(path.join(os.tmpdir(), `photo-drop-files-${tag}`));
  const ctx: Ctx = { lang, theme, width, signed, anon, files };
  const mock = await browser.newPage({
    viewport: { width: Math.max(width + 80, 400), height: 900 },
  });
  await mock.goto(`file:///${MOCKUP_PHOTOS.file.replace(/\\/g, '/')}`);
  const cells: Cell[] = [];
  const failures: string[] = [];
  try {
    for (const scene of SCENES) {
      if (only && !only.includes(scene.key)) continue;
      const base = path.join(dir, `${scene.key}-${lang}-${theme}-${width}`);
      const mockTexts = await shootMockup(
        mock,
        MOCKUP_SCENE[scene.key],
        lang,
        theme,
        width,
        `${base}-mockup.png`,
      );
      let page: Page | undefined;
      const requests: string[] = [];
      try {
        const opening = scene.open(ctx);
        // count image requests of the whole scene, also those made while the page opens
        page = await opening;
        page.on('request', (r) => {
          if (/\/uploads\/[^/]+\/(thumbnail|preview)/.test(r.url()))
            requests.push(r.url());
        });
        await ready(page);
        const settings = await assertSettings(page, lang, theme);
        await page.screenshot({
          path: `${base}-app.png`,
          fullPage: scene.key !== 'viewer',
        });
        const m = await page.evaluate(measureInPage, width <= 320);
        const appTexts = await page.evaluate(textsOf, 'body');
        const axe = await new AxeBuilder({ page })
          .withTags(['wcag2a', 'wcag2aa', 'wcag21aa'])
          .analyze()
          .then((r) =>
            r.violations.map(
              (v) =>
                `${v.id}(${v.nodes.length}): ${v.nodes[0]?.target.join(' ').slice(0, 60)}`,
            ),
          )
          .catch((e: unknown) => [
            `axe failed: ${(e as Error).message.slice(0, 80)}`,
          ]);
        const nm = new Set(appTexts.map(norm));
        const mm = new Set(mockTexts.map(norm));
        const cell: Cell = {
          scene: scene.key,
          mockupKey: MOCKUP_SCENE[scene.key],
          scrollW: m.scrollW,
          viewW: m.viewW,
          hScroll: m.scrollW > m.viewW + 1,
          lang: settings.lang,
          theme: settings.theme,
          langOk: settings.langOk,
          themeOk: settings.themeOk,
          imageRequests: requests.length,
          overflowers: m.overflowers,
          overlaps: m.overlaps,
          offscreen: m.offscreen,
          clipped: m.clipped,
          smallTargets: m.smallTargets,
          axe,
          h1: m.h1,
          appTexts,
          mockTexts,
          missingInApp: mockTexts.filter((t) => !nm.has(norm(t))),
          extraInApp: appTexts.filter((t) => !mm.has(norm(t))),
        };
        cells.push(cell);
      } catch (e) {
        failures.push(`${scene.key}: ${(e as Error).message.split('\n')[0]}`);
      } finally {
        await page?.close().catch(() => undefined);
        await anons
          .pop()
          ?.close()
          .catch(() => undefined);
      }
    }
  } finally {
    fs.mkdirSync(path.join(OUT, 'metryki'), { recursive: true });
    fs.writeFileSync(
      path.join(OUT, 'metryki', `${tag}.json`),
      JSON.stringify({ cells, failures }, null, 1),
    );
    await mock.close();
    await signed.close();
    for (const a of anons) await a.close().catch(() => undefined);
  }
  return { cells, failures };
}

test.describe.configure({ mode: 'parallel' });

for (const lang of LANGS) {
  for (const theme of THEMES) {
    for (const width of WIDTHS) {
      test(`photo drop ${lang} ${theme} ${width}`, async ({ browser }) => {
        test.setTimeout(900_000);
        const { cells, failures } = await runVariant(
          browser,
          lang,
          theme,
          width,
        );
        const bad: string[] = [...failures];
        for (const c of cells) {
          if (!c.langOk) bad.push(`${c.scene}: language is ${c.lang}`);
          if (!c.themeOk) bad.push(`${c.scene}: theme is ${c.theme}`);
          if (c.hScroll)
            bad.push(`${c.scene}: horizontal scroll ${c.scrollW}>${c.viewW}`);
          if (c.overlaps.length)
            bad.push(`${c.scene}: overlap ${c.overlaps.join('; ')}`);
          if (c.offscreen.length)
            bad.push(`${c.scene}: offscreen ${c.offscreen.join('; ')}`);
          if (c.clipped.length)
            bad.push(`${c.scene}: clipped ${c.clipped.join('; ')}`);
          if (width === 320 && c.smallTargets.length)
            bad.push(`${c.scene}: small targets ${c.smallTargets.join('; ')}`);
          const cd = SCENES.find((s) => s.key === c.scene)?.closedOrDenied;
          if (cd && c.imageRequests > 0)
            bad.push(`${c.scene}: ${c.imageRequests} image requests`);
        }
        expect.soft(bad, bad.join('\n')).toEqual([]);
      });
    }
  }
}
