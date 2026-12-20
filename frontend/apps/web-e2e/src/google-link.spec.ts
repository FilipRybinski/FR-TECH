import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

import { mockGoogleLink } from './support/google-link-mock';
import {
  mockIdentity,
  SIGN_IN_CODE,
  TEST_PASSWORD,
  TEST_USER,
  TWO_FACTOR_CODE,
} from './support/identity-mock';

const WIDTHS = [320, 768, 1280];

test('b1 to b6: e-mail code, question, connected, mail notice', async ({
  page,
}) => {
  await mockIdentity(page);
  const link = await mockGoogleLink(page, TEST_USER.email);
  await page.goto('/link-google');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Ten adres ma już konto',
  );
  await expect(page.getByTestId('google-link-email')).toHaveText(
    TEST_USER.email,
  );
  await page.getByTestId('google-link-by-code').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Wpisz kod z e-maila',
  );
  await page.getByTestId('google-link-code').fill(SIGN_IN_CODE);
  await page.getByTestId('google-link-submit').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Połączyć konto Google?',
  );
  expect(link.confirms()).toBe(0);
  await page.getByTestId('google-link-confirm').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Google połączone',
  );
  expect(link.confirms()).toBe(1);
  await expect(page.getByTestId('google-link-settings')).toHaveAttribute(
    'href',
    '/app/settings/security',
  );
});

test('b2e: a wrong code connects nothing', async ({ page }) => {
  await mockIdentity(page);
  const link = await mockGoogleLink(page, TEST_USER.email);
  await page.goto('/link-google');
  await page.getByTestId('google-link-by-code').click();
  await page.getByTestId('google-link-code').fill('000000');
  await page.getByTestId('google-link-submit').click();
  await expect(page.getByTestId('google-link-wrong')).toContainText(
    'Ten kod nie pasuje lub wygasł.',
  );
  expect(link.confirms()).toBe(0);
});

test('b2p, b3, b3b: password, then the second step before the question', async ({
  page,
}) => {
  await mockIdentity(page, { twoFactorEnabled: true });
  const link = await mockGoogleLink(page, TEST_USER.email);
  await page.goto('/link-google');
  await page.getByTestId('google-link-by-password').click();
  await page.getByTestId('google-link-password').fill(TEST_PASSWORD);
  await page.getByTestId('google-link-submit').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Jeszcze weryfikacja dwuetapowa',
  );
  expect(link.confirms()).toBe(0);
  await page.getByTestId('google-link-code').fill('999999');
  await page.getByTestId('google-link-submit').click();
  await expect(page.getByTestId('google-link-wrong')).toContainText(
    'Ten kod nie pasuje.',
  );
  await page.getByTestId('google-link-recovery-toggle').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Wpisz kod zapasowy',
  );
  await page.getByTestId('google-link-recovery-toggle').click();
  await page.getByTestId('google-link-code').fill(TWO_FACTOR_CODE);
  await page.getByTestId('google-link-submit').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Połączyć konto Google?',
  );
});

test('b4n: a lost connection changes nothing and can be repeated', async ({
  page,
}) => {
  await mockIdentity(page);
  const link = await mockGoogleLink(page, TEST_USER.email, {
    confirmError: 'network',
  });
  await page.goto('/link-google');
  await page.getByTestId('google-link-by-code').click();
  await page.getByTestId('google-link-code').fill(SIGN_IN_CODE);
  await page.getByTestId('google-link-submit').click();
  await page.getByTestId('google-link-confirm').click();
  await expect(page.getByTestId('google-link-failed')).toContainText(
    'Nic nie zostało zmienione.',
  );
  await page.getByTestId('google-link-confirm').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Google połączone',
  );
  expect(link.confirms()).toBe(2);
});

test('"Nie teraz" declines and leaves for the settings', async ({ page }) => {
  await mockIdentity(page);
  const link = await mockGoogleLink(page, TEST_USER.email);
  await page.goto('/link-google');
  await page.getByTestId('google-link-by-code').click();
  await page.getByTestId('google-link-code').fill(SIGN_IN_CODE);
  await page.getByTestId('google-link-submit').click();
  await page.getByTestId('google-link-decline').click();
  await expect(page).toHaveURL(/\/app\/settings\/security/);
  expect(link.declines()).toBe(1);
  expect(link.confirms()).toBe(0);
});

test('b7 and b8: an expired request and one of another browser', async ({
  page,
}) => {
  await mockIdentity(page);
  await mockGoogleLink(page, TEST_USER.email, { state: 'expired' });
  await page.goto('/link-google');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Połączenie wygasło',
  );
  await expect(page.getByTestId('google-link-restart')).toHaveAttribute(
    'href',
    '/Identity/Google/Start',
  );
  await page.unroute('**/Identity/Google/Link');
  await mockGoogleLink(page, TEST_USER.email, { state: 'unavailable' });
  await page.goto('/link-google');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Nie dokończymy połączenia',
  );
});

test('b9: Google sign-in failed', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/google-failed');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Nie udało się zalogować przez Google',
  );
  await expect(page.getByTestId('google-failed-code')).toHaveAttribute(
    'href',
    '/login?method=code',
  );
});

for (const width of WIDTHS) {
  test(`the link screens are accessible at ${width} px @a11y`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockIdentity(page);
    await mockGoogleLink(page, TEST_USER.email);
    await page.goto('/link-google');
    await expect(page.getByTestId('google-link-by-code')).toBeVisible();
    const scrolls = await page.evaluate(
      () => document.documentElement.scrollWidth > window.innerWidth,
    );
    expect(scrolls).toBe(false);
    const tags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
    const start = await new AxeBuilder({ page }).withTags(tags).analyze();
    expect(start.violations).toEqual([]);
    await page.getByTestId('google-link-by-code').click();
    await expect(page.getByTestId('google-link-code')).toBeVisible();
    const code = await new AxeBuilder({ page }).withTags(tags).analyze();
    expect(code.violations).toEqual([]);
  });
}

test('b10n: the Google card in the security settings is not connected', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await page.route('**/Identity/Google/Available', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: 'true',
    }),
  );
  await page.goto('/app/settings/security');
  const card = page.getByTestId('google-card');
  await expect(
    card.getByRole('heading', { name: 'Połączone konta' }),
  ).toBeVisible();
  await expect(card.getByText('Niepołączone')).toBeVisible();
  await expect(card.getByTestId('google-connect')).toHaveText('Połącz');
  await expect(
    card.getByText('Połączenie zaczyna się od potwierdzenia, że to Ty.'),
  ).toBeVisible();
  const result = await new AxeBuilder({ page })
    .include('[data-testid="google-card"]')
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(result.violations).toEqual([]);
});
