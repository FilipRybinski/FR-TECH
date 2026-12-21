import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { signInContext } from './support/accounts';
import { EVIDENCE, THEMES, WIDTHS } from './support/env';
import { newVisitor, setLanguage, setTheme } from './support/page';
import { poolTwoFactor } from './support/pool';

/**
 * P11 and P7 on the live stack: at 320, 768 and 1280 px, PL and EN, light and dark. Nothing scrolls sideways, the settings
 * tabs show full labels, the mobile menu carries About and Contact, and the "On this page" shortcut moves focus to its heading.
 */
for (const lang of ['pl', 'en'] as const) {
  for (const theme of THEMES) {
    for (const width of WIDTHS) {
      test(`P11+P7 ${lang} ${theme} ${width}`, async ({ browser }) => {
        test.setTimeout(120_000);
        const account = await poolTwoFactor('twofa', 'p11p7');
        const dir = path.join(EVIDENCE, 'p11-p7');
        fs.mkdirSync(dir, { recursive: true });
        const ctx = await newVisitor(browser, lang, theme, width);
        const page = await ctx.newPage();
        await signInContext(ctx, account);
        await page.goto('/app/settings/security');
        await page
          .locator('#splash')
          .waitFor({ state: 'detached' })
          .catch(() => undefined);
        await setLanguage(page, lang);
        await setTheme(page, theme);
        await page.goto('/app/settings/security');
        await page
          .locator('#splash')
          .waitFor({ state: 'detached' })
          .catch(() => undefined);
        await expect(page.locator('#st-sessions')).toBeVisible();
        expect(
          await page.evaluate(() => document.documentElement.lang.slice(0, 2)),
        ).toBe(lang);
        expect(
          await page.evaluate(() =>
            document.documentElement.classList.contains('dark'),
          ),
        ).toBe(theme === 'dark');
        const name = `${lang}-${theme}-${width}`;

        const overflow = await page.evaluate(() => ({
          doc:
            document.documentElement.scrollWidth -
            document.documentElement.clientWidth,
          tabs: (() => {
            const n = document
              .querySelector(
                'nav[aria-label] a[routerlink], nav a[href$="/profile"]',
              )
              ?.closest('nav');
            return n ? n.scrollWidth - n.clientWidth : 0;
          })(),
        }));
        expect(overflow.doc).toBeLessThanOrEqual(0);
        expect(overflow.tabs).toBeLessThanOrEqual(0);
        const tabNames = await page
          .locator(
            'nav a[href$="/profile"], nav a[href$="/security"], nav a[href$="/account"]',
          )
          .allInnerTexts();
        expect(tabNames).toHaveLength(3);
        // every tab label is shown in full (not clipped by its own box)
        const clipped = await page.evaluate(
          () =>
            [
              ...document.querySelectorAll<HTMLElement>(
                'nav a[href$="/profile"], nav a[href$="/security"], nav a[href$="/account"]',
              ),
            ].filter((a) => a.scrollWidth > a.clientWidth + 1).length,
        );
        expect(clipped).toBe(0);

        const topNavVisible = page
          .locator(
            'nav[aria-label="Główna nawigacja"], nav[aria-label="Main navigation"]',
          )
          .first();
        if (width < 640) await expect(topNavVisible).toBeHidden();

        await page.screenshot({
          path: path.join(dir, `bezpieczenstwo-${name}.png`),
          fullPage: true,
        });

        // P7: open the list, go to Active sessions with the keyboard
        await page.getByTestId('page-shortcuts').locator('summary').click();
        await page.screenshot({
          path: path.join(dir, `skroty-otwarte-${name}.png`),
        });
        const link = page
          .getByTestId('page-shortcuts')
          .locator('a[href="#st-sessions"]');
        await link.focus();
        await page.keyboard.press('Enter');
        await expect(page.locator('#st-sessions')).toBeFocused();
        await expect(page.locator('#st-sessions')).toBeInViewport();
        expect(
          await page
            .getByTestId('page-shortcuts')
            .evaluate((d: HTMLDetailsElement) => d.open),
        ).toBe(false);
        await page.screenshot({
          path: path.join(dir, `skroty-sesje-${name}.png`),
        });

        // P11: mobile menu carries About and Contact
        if (width < 640) {
          await page
            .getByRole('button', { name: /Menu|menu|Open|Otwórz/i })
            .first()
            .click();
          const sheet = page.getByRole('dialog');
          await expect(
            sheet.getByRole('link', { name: /^(O mnie|O nas|About)/ }).first(),
          ).toBeVisible();
          await expect(
            sheet.getByRole('link', { name: /^(Kontakt|Contact)$/ }).first(),
          ).toBeVisible();
          await page.waitForTimeout(700);
          await page.screenshot({ path: path.join(dir, `menu-${name}.png`) });
        }
        await ctx.close();
      });
    }
  }
}
