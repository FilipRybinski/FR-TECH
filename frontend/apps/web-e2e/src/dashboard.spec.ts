import { expect, type Page, test } from '@playwright/test';

import { mockIdentity, TEST_USER } from './support/identity-mock';
import { mockPhotoDrop } from './support/photo-drop-mock';

test.beforeEach(async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page);
});

/** Signs out from the visible user panel; returns to the landing page. */
async function signOut(page: Page) {
  await page.getByRole('button', { name: 'Wyloguj się' }).click();
  await page.waitForURL(/\/$/);
}

test(
  'switches modules from the sidebar',
  { tag: '@desktop' },
  async ({ page }) => {
    await page.goto('/app');
    await expect(page).toHaveURL(/\/app\/dashboard$/);
    await page.getByRole('link', { name: 'Zbiórka zdjęć' }).click();
    await expect(page).toHaveURL(/\/app\/photo-drop$/);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Zbiórka zdjęć',
    );
    await expect(page).toHaveTitle('Zbiórka zdjęć | FR-TECH');
    await expect(
      page.getByRole('link', { name: 'Zbiórka zdjęć' }),
    ).toHaveAttribute('aria-current', 'page');
  },
);

test('signs out from the sidebar', { tag: '@desktop' }, async ({ page }) => {
  await page.goto('/app/dashboard');
  await expect(
    page.getByText(TEST_USER.email).filter({ visible: true }),
  ).toBeVisible();
  await signOut(page);
  await page.goto('/app/dashboard');
  await expect(page).toHaveURL(/\/login/);
});

test(
  'mobile menu opens as a sheet and closes after navigation',
  { tag: '@mobile' },
  async ({ page }) => {
    await page.goto('/app/dashboard');
    await page.getByRole('button', { name: 'Otwórz menu' }).click();
    const photos = page.getByRole('link', { name: 'Zbiórka zdjęć' });
    await expect(photos).toBeVisible();
    await photos.click();
    await expect(page).toHaveURL(/\/app\/photo-drop$/);
    await expect(photos).toBeHidden();
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Zbiórka zdjęć',
    );
  },
);

test('signs out from the mobile menu', { tag: '@mobile' }, async ({ page }) => {
  await page.goto('/app/dashboard');
  await page.getByRole('button', { name: 'Otwórz menu' }).click();
  await expect(
    page.getByText(TEST_USER.email).filter({ visible: true }),
  ).toBeVisible();
  await signOut(page);
  await page.goto('/app/dashboard');
  await expect(page).toHaveURL(/\/login/);
});

test('a signed-in user starts on the dashboard, not the landing page', async ({
  page,
}) => {
  await page.goto('/');
  await expect(page).toHaveURL(/\/app\/dashboard$/);
});

test(
  'public pages show "Pulpit" instead of the guest options',
  { tag: '@desktop' },
  async ({ page }) => {
    await page.goto('/cv');
    const nav = page.getByRole('navigation', { name: 'Główna nawigacja' });
    await expect(nav.getByRole('link', { name: 'Zaloguj się' })).toHaveCount(0);
    await expect(nav.getByRole('link', { name: 'Załóż konto' })).toHaveCount(0);
    await expect(nav.getByRole('link', { name: 'Moduły' })).toHaveCount(0);
    await nav.getByRole('link', { name: 'Pulpit' }).click();
    await expect(page).toHaveURL(/\/app\/dashboard$/);
  },
);

test(
  'after signing out the landing page shows again',
  { tag: '@desktop' },
  async ({ page }) => {
    await page.goto('/app/dashboard');
    await signOut(page);
    await expect(page.getByRole('heading', { level: 1 })).toContainText(
      'kosztować',
    );
    await expect(
      page.getByRole('link', { name: 'Zaloguj się' }).first(),
    ).toBeVisible();
  },
);

test('with the panel flag off a signed-in user stays on the landing page', async ({
  page,
}) => {
  await mockIdentity(page, {
    signedIn: true,
    featureFlags: { dashboard: false },
  });
  await page.goto('/app/dashboard');
  await expect(page).toHaveURL(/\/$/);
  await expect(page.getByRole('heading', { level: 1 })).toContainText(
    'kosztować',
  );
  await expect(page.getByRole('link', { name: 'Zaloguj się' })).toHaveCount(0);
});

test('the welcome hint leads to "set a password", which e-mails a link', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true, newAccount: true });
  await page.goto('/app/dashboard');
  const hint = page.getByTestId('welcome-hint');
  await expect(hint).toContainText('Konto jest gotowe.');
  await hint.getByRole('button', { name: 'Ustaw hasło' }).click();
  await expect(page).toHaveURL(/\/app\/settings\/security#password$/);
  await expect(page.locator('#password')).toBeFocused();
  await page
    .getByRole('button', { name: 'Wyślij link do ustawienia hasła' })
    .click();
  await expect(
    page.getByText('Wysłaliśmy link na Twój adres e-mail.'),
  ).toBeVisible();
});

test('the welcome hint can be dismissed', async ({ page }) => {
  await mockIdentity(page, { signedIn: true, newAccount: true });
  await page.goto('/app/dashboard');
  await page
    .getByTestId('welcome-hint')
    .getByRole('button', { name: 'Zamknij' })
    .click();
  await expect(page.getByTestId('welcome-hint')).toHaveCount(0);
});

test(
  'signing out forgets the remembered address and "Zapamiętaj mnie" (shared computer)',
  { tag: '@desktop' },
  async ({ page }) => {
    await page.addInitScript(
      ([key, email]) => {
        if (!sessionStorage.getItem('seeded')) {
          sessionStorage.setItem('seeded', '1');
          localStorage.setItem(key, email);
        }
      },
      ['frtech.login.email', TEST_USER.email],
    );
    await page.goto('/app/dashboard');
    expect(
      await page.evaluate(() => localStorage.getItem('frtech.login.email')),
    ).toBe(TEST_USER.email);
    await signOut(page);
    expect(
      await page.evaluate(() => localStorage.getItem('frtech.login.email')),
    ).toBeNull();
    await page.goto('/login');
    await expect(page.getByLabel('E-mail')).toHaveValue('');
    await expect(page.getByLabel('Zapamiętaj mnie')).not.toBeChecked();
  },
);
