import { type Browser, type Page } from '@playwright/test';
import { type Lang, MOCKUP, type Theme } from './env';

export interface MockupOptions {
  ctx?: string;
  tf?: boolean;
}

/** Renders one mockup state with the same language, theme and width; returns the device frame screenshot. */
export async function shootMockup(
  browser: Browser,
  state: string,
  lang: Lang,
  theme: Theme,
  width: number,
  file: string,
  options: MockupOptions = {},
): Promise<{ file: string; text: string; heading: string }> {
  const page: Page = await browser.newPage({
    viewport: { width: Math.max(width + 80, 400), height: 900 },
  });
  try {
    await page.goto(`file:///${MOCKUP.replace(/\\/g, '/')}`);
    // S and render() are lexical globals of the mockup page, so they are reached with an expression string.
    const settings = JSON.stringify({
      view: state,
      lang,
      theme,
      w: width,
      ctx: options.ctx ?? '',
      tf: options.tf,
    });
    await page.evaluate(
      `(() => { const o = ${settings}; S.lang = o.lang; S.theme = o.theme; S.w = o.w; S.view = o.view; if (o.ctx) S.ctx = o.ctx; if (o.tf !== undefined) S.tf = o.tf; render(); })()`,
    );
    await page.waitForTimeout(150);
    await page.locator('#dev').screenshot({ path: file });
    return await page.evaluate(
      (f) => ({
        file: f,
        text: (document.querySelector('#dev') as HTMLElement).innerText,
        heading:
          (
            document.querySelector(
              '#dev h1, #dev h2, #dev h3',
            ) as HTMLElement | null
          )?.innerText ?? '',
      }),
      file,
    );
  } finally {
    await page.close();
  }
}
