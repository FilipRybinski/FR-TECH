import { writeFile } from 'node:fs/promises';

import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page, type TestInfo } from '@playwright/test';

import { mockIdentity, TEST_USER, VALID_TOKEN } from './support/identity-mock';
import { EVENT_ID, GUEST_CODE, mockPhotoDrop } from './support/photo-drop-mock';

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

test('login by e-mail code and Google are accessible @a11y', async ({
  page,
}, testInfo) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByRole('button', { name: 'Kod z e-maila' }).click();
  await audit(page, testInfo, undefined, 'code-step-1');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByRole('button', { name: 'Wyślij kod', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Wpisz kod' })).toBeVisible();
  await audit(page, testInfo, undefined, 'code-step-2');
  await page.getByLabel('Kod z e-maila').fill('000000');
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page.getByRole('alert')).toBeVisible();
  await audit(page, testInfo, undefined, 'code-error');
  await page.getByRole('button', { name: 'Wróć do logowania' }).click();
  await page.getByRole('button', { name: 'Google' }).click();
  await audit(page, testInfo, undefined, 'google-tab');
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
  await expect(page.getByText('1 / 1 plików wysłanych')).toBeVisible();
  expect(cloud.received()).toBe(photo.length);
  await audit(page, testInfo, undefined, 'guest-upload-complete');

  await expect(
    page.getByRole('heading', { name: 'Zdjęcia zostały wysłane' }),
  ).toBeVisible();
});

test('public photo upload asks for the PIN accessibly @a11y', async ({
  page,
}, testInfo) => {
  await mockIdentity(page);
  await mockPhotoDrop(page, { pin: '123456' });
  await page.goto(`/e/${GUEST_CODE}`);
  await expect(page.getByText('Podaj PIN zbiórki')).toBeVisible();
  await audit(page, testInfo, undefined, 'guest-pin');
  await page.getByLabel(/PIN \(4–6 cyfr\)/).fill('111111');
  await page.getByRole('button', { name: 'Odblokuj zbiórkę' }).click();
  await expect(page.getByRole('alert').first()).toBeVisible();
  await audit(page, testInfo, undefined, 'guest-pin-error');
});

test('end reminder switch on the collection page is accessible @a11y', async ({
  page,
}, testInfo) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, {
    withEvent: true,
    closesAt: new Date(Date.now() + 10 * 24 * 3600 * 1000).toISOString(),
  });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);
  const reminder = page.getByRole('switch', {
    name: /Przypomnij mi e-mailem 24 h przed końcem zbiórki/,
  });
  await expect(reminder).toBeVisible();
  await audit(page, testInfo, 'app-end-reminder-row', 'end-reminder-off');

  await reminder.click();
  await expect(reminder).toHaveAttribute('aria-checked', 'true');
  await audit(page, testInfo, 'app-end-reminder-row', 'end-reminder-on');
});

test('notification inbox is accessible @a11y', async ({ page }, testInfo) => {
  // Entry animations would make axe sample half-faded text under load.
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await mockIdentity(page, { signedIn: true });
  await page.goto('/app/notifications');
  await expect(
    page.getByRole('heading', { level: 1, name: 'Skrzynka powiadomień' }),
  ).toBeVisible();
  await expect(page.locator('[data-inbox-id]')).toHaveCount(2);
  await audit(page, testInfo, undefined, 'inbox-list');

  const unread = page.getByRole('button', {
    name: 'Nieprzeczytane',
    exact: true,
  });
  const unreadList = page.waitForResponse(
    (r) =>
      r.url().includes('/Notification/inbox') && r.url().includes('unread'),
  );
  await unread.click();
  await unreadList;
  await expect(unread).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('[data-inbox-id]').first()).toBeVisible();
  await expect(page.locator('[data-inbox-skeleton]')).toHaveCount(0);
  await audit(page, testInfo, undefined, 'inbox-unread');

  // With the "Usunięto. Cofnij" bar on screen.
  await page
    .getByRole('button', { name: /^Usuń: / })
    .first()
    .click();
  await expect(page.locator('[data-inbox-undo]')).toBeVisible();
  await audit(page, testInfo, undefined, 'inbox-undo-bar');
});

test('landing page and terms are accessible @a11y', async ({
  page,
}, testInfo) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await mockIdentity(page);
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await audit(page, testInfo, undefined, 'landing');

  await page.goto('/terms');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await audit(page, testInfo, undefined, 'terms');
});

test('dashboard and account settings are accessible @a11y', async ({
  page,
}, testInfo) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page);
  await page.goto('/app/dashboard');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await audit(page, testInfo, undefined, 'dashboard');

  await page.getByRole('button', { name: 'Edytuj pulpit' }).click();
  await page
    .getByRole('button', { name: 'Dodaj: Zbiórka zdjęć', exact: true })
    .click();
  await expect(
    page.getByRole('button', { name: 'Przeciągnij: Zbiórka zdjęć' }),
  ).toBeVisible();
  await audit(page, testInfo, undefined, 'dashboard-edit');

  await page.goto('/app/settings/security');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await audit(page, testInfo, undefined, 'settings');

  await page
    .getByRole('button', { name: 'Ustawienia', exact: true })
    .filter({ visible: true })
    .click();
  await expect(page.getByRole('menuitem', { name: 'Regulamin' })).toBeVisible();
  await audit(page, testInfo, undefined, 'gear-menu');
});

test('the page for a missing address is accessible @a11y', async ({
  page,
}, testInfo) => {
  await mockIdentity(page);
  await page.goto('/nie-ma');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await audit(page, testInfo, undefined, 'not-found');
});

test('the "no second step" request and the link pages are accessible @a11y', async ({
  page,
}, testInfo) => {
  await mockIdentity(page, { twoFactorEnabled: true });
  await page.goto(`/disable-two-factor#token=${VALID_TOKEN}`);
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await audit(page, testInfo, undefined, 'disable-two-factor');
  await page.goto(`/not-me#token=${VALID_TOKEN}`);
  await expect(page.getByTestId('not-me-confirm')).toBeVisible();
  await audit(page, testInfo, undefined, 'not-me');
  await page.getByTestId('not-me-confirm').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Konto zabezpieczone',
  );
  await audit(page, testInfo, undefined, 'not-me-done');
});

test('the banner and the trusted browsers are accessible @a11y', async ({
  page,
}, testInfo) => {
  await mockIdentity(page, {
    signedIn: true,
    twoFactorEnabled: true,
    disablePending: true,
  });
  await page.goto('/app/dashboard');
  await expect(page.getByTestId('two-factor-banner')).toBeVisible();
  await audit(page, testInfo, undefined, 'banner');
  await page.goto('/app/settings/security');
  await expect(page.getByTestId('trusted-browsers')).toContainText(
    'Chrome na Windows',
  );
  await audit(page, testInfo, undefined, 'security');
});
