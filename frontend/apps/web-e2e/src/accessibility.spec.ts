import { writeFile } from 'node:fs/promises';

import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page, type TestInfo } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';
import { GUEST_CODE, mockPhotoDrop } from './support/photo-drop-mock';

async function audit(
  page: Page,
  testInfo: TestInfo,
  target?: string,
  state = 'axe',
): Promise<void> {
  const builder = new AxeBuilder({ page }).withTags([
    'wcag2a',
    'wcag2aa',
    'wcag21a',
    'wcag21aa',
    'wcag22aa',
  ]);
  if (target) builder.include(target);
  const result = await builder.analyze();

  const path = testInfo.outputPath(state + '.json');
  await writeFile(path, JSON.stringify(result, null, 2));
  await testInfo.attach(state, { path, contentType: 'application/json' });

  expect(result.violations).toEqual([]);
}

test('login is accessible @a11y', async ({ page }, testInfo) => {
  await mockIdentity(page);
  await page.goto('/login');
  await expect(
    page.getByRole('button', { name: 'Zaloguj się', exact: true }),
  ).toBeVisible();
  await audit(page, testInfo);
});

test('two-factor setup dialog is accessible @a11y', async ({
  page,
}, testInfo) => {
  await mockIdentity(page, { signedIn: true });
  await page.goto('/app/settings/security');
  await page
    .getByRole('button', { name: 'Włącz weryfikację dwuetapową' })
    .click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await audit(page, testInfo, '[role="dialog"]');
});

test('public photo upload is accessible @a11y', async ({ page }, testInfo) => {
  await mockIdentity(page);
  const cloud = await mockPhotoDrop(page);
  await page.goto(`/e/${GUEST_CODE}`);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Wesele Ani i Tomka',
  );
  await audit(page, testInfo, undefined, 'guest-before-upload');

  await page.getByLabel(/Twoje imię/).fill('Kasia');
  const photo = Buffer.from(
    'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a0uUAAAAASUVORK5CYII=',
    'base64',
  );
  const picker = page.locator('input[type="file"][multiple]').first();
  await picker.focus();
  await expect(picker).toBeFocused();
  await picker.setInputFiles({
    name: 'zdjecie.png',
    mimeType: 'image/png',
    buffer: photo,
  });
  await expect(page.getByText('Wysłano ✓')).toBeVisible();
  expect(cloud.received()).toBe(photo.length);
  await audit(page, testInfo, undefined, 'guest-upload-complete');

  await page
    .getByRole('button', { name: 'Gotowe – pokaż podsumowanie' })
    .press('Enter');
  await expect(
    page.getByRole('heading', { name: 'Dziękujemy, Kasia!' }),
  ).toBeVisible();
  await audit(page, testInfo, undefined, 'guest-summary');
});
