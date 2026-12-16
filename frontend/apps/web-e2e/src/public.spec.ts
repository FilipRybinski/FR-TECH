import { expect, type Page, test } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';

test.beforeEach(async ({ page }) => {
  await mockIdentity(page);
});

test('landing page shows the hero in dark mode by default', async ({
  page,
}) => {
  await page.goto('/');
  await expect(page).toHaveTitle('FR-TECH: darmowe narzędzia dla każdego');
  await expect(page.getByRole('heading', { level: 1 })).toContainText(
    'kosztować',
  );
  await expect(page.locator('html')).toHaveClass(/dark/);
});

test('theme toggle switches to light mode and remembers it', async ({
  page,
}) => {
  await page.goto('/');
  await page
    .getByRole('button', { name: 'Przełącz tryb jasny / ciemny' })
    .click();
  await expect(page.locator('html')).not.toHaveClass(/dark/);
  await page.reload();
  await expect(page.locator('html')).not.toHaveClass(/dark/);
});

test(
  'language toggle switches the page to English',
  { tag: '@desktop' },
  async ({ page }) => {
    await page.goto('/');
    await page
      .getByRole('button', { name: 'Język: polski. Zmień na angielski' })
      .click();
    await expectEnglish(page);
  },
);

test(
  'the mobile menu has the language row',
  { tag: '@mobile' },
  async ({ page }) => {
    await page.goto('/');
    await page.getByRole('button', { name: 'Menu' }).click();
    await page
      .getByRole('button', { name: 'Język: polski. Zmień na angielski' })
      .filter({ visible: true })
      .click();
    await expectEnglish(page);
  },
);

async function expectEnglish(page: Page) {
  await expect(page.getByRole('heading', { level: 1 })).toContainText(
    'cost a thing',
  );
  await expect(page).toHaveTitle('FR-TECH: free tools for everyone');
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
}

test(
  'navigates from the landing page to the CV page',
  { tag: '@desktop' },
  async ({ page }) => {
    await page.goto('/');
    await page
      .getByRole('navigation', { name: 'Główna nawigacja' })
      .getByRole('link', { name: 'CV i współpraca' })
      .click();
    await expect(page).toHaveURL(/\/cv$/);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  },
);

test(
  'navigates to the CV page from the mobile menu',
  { tag: '@mobile' },
  async ({ page }) => {
    await page.goto('/');
    await page.getByRole('button', { name: 'Menu' }).click();
    await page
      .locator('[id^="public-menu-"]')
      .getByRole('link', { name: 'CV i współpraca' })
      .click();
    await expect(page).toHaveURL(/\/cv$/);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  },
);

test('an unknown address shows "Nie ma takiej strony" and keeps the address', async ({
  page,
}) => {
  await page.goto('/nie-ma');
  await expect(page).toHaveURL(/\/nie-ma$/);
  await expect(
    page.getByRole('heading', { level: 1, name: 'Nie ma takiej strony' }),
  ).toBeVisible();
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute(
    'content',
    'noindex',
  );
  await page.getByRole('button', { name: 'Wróć na stronę główną' }).click();
  await expect(page).toHaveURL(/\/$/);
});

test('the old idea link opens the landing page and the idea form is gone', async ({
  page,
}) => {
  await page.goto('/#idea');
  await expect(page).toHaveURL(/\/$|\/#idea$/);
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await expect(page.locator('#idea')).toHaveCount(0);
  await expect(page.getByText(/pomys/i)).toHaveCount(0);
});

test.describe('section links (Motion)', () => {
  test(
    'a nav link scrolls smoothly to the section and reveals it',
    { tag: '@desktop' },
    async ({ page }) => {
      await page.goto('/');
      const section = page.locator('#how-it-works');
      // Below the fold: hidden until it scrolls into view.
      await expect(section.getByRole('listitem').first()).toHaveCSS(
        'opacity',
        '0',
      );

      await page
        .getByRole('navigation', { name: 'Główna nawigacja' })
        .getByRole('link', { name: 'Jak to działa' })
        .click();
      await expect(page).toHaveURL(/\/#how-it-works$/);
      await expect(section).toBeInViewport();
      await expect(section.getByRole('listitem').first()).toHaveCSS(
        'opacity',
        '1',
      );
    },
  );

  test('the CV contact link scrolls to the form', async ({ page }) => {
    await page.goto('/cv');
    await page
      .locator('a[href="/cv#contact"]')
      .filter({ visible: true })
      .first()
      .click();
    await expect(page.locator('#contact')).toBeInViewport();
    await expect(page.locator('#contact')).toHaveCSS('opacity', '1');
  });

  test.describe('with reduced motion', () => {
    test.use({ reducedMotion: 'reduce' });

    test('all sections are visible without scrolling', async ({ page }) => {
      await page.goto('/cv');
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
      await expect(page.locator('#contact')).toHaveCSS('opacity', '1');
    });
  });
});
