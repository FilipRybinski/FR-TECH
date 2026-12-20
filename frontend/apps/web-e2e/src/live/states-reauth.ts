/* eslint-disable playwright/no-standalone-expect -- state steps run inside the matrix test */
import { expect, type Page } from '@playwright/test';
import { signInContext } from './support/accounts';
import { awaitCooldown } from './support/flows';
import { readPool, type PoolKey } from './support/pool';
import { type LiveState } from './support/types';

/**
 * c-series: the "confirm it is you" dialog, reached from Settings → Security → "Połącz" (context "link").
 * A modal blocks the language and theme toggles, so every state also knows how to bring its dialog back (`reopen`).
 */
const dialog = (page: Page) => page.getByRole('dialog');
const confirmButton = (page: Page) =>
  dialog(page).getByRole('button', { name: /^(Potwierdź|Confirm)$/ });
const account = (key: PoolKey) => {
  const a = readPool()[key];
  if (!a) throw new Error(`pool account ${key} missing`);
  return a;
};

const openDialog = async (page: Page) => {
  await page.getByTestId('google-connect').click();
  // entry animation: measured in the first frames, before it settles
  const animations = await page.evaluate(
    () =>
      document
        .querySelector('.cdk-overlay-container')
        ?.getAnimations({ subtree: true }).length ?? 0,
  );
  expect(animations, 'entry animation of the dialog').toBeGreaterThan(0);
  await expect(page.getByTestId('reauth-title')).toBeVisible();
};

const insideDialog = (page: Page) =>
  page.evaluate(() => !!document.activeElement?.closest('[role="dialog"]'));

/** Live proof: Tab and Shift+Tab stay in the dialog, Esc closes it and focus returns to the opener. */
const keyboardCycle = async (page: Page) => {
  for (const key of ['Tab', 'Shift+Tab']) {
    for (let i = 0; i < 6; i++) {
      await page.keyboard.press(key);
      expect(await insideDialog(page), key + ' step ' + i).toBe(true);
    }
  }
  await page.keyboard.press('Escape');
  await expect(dialog(page)).toBeHidden();
  await expect(page.getByTestId('google-connect')).toBeFocused();
};

const submitPassword = async (page: Page, password: string) => {
  await dialog(page).locator('#reauth-password').fill(password);
  await confirmButton(page).click();
};

/** Signed in, on the security page; `steps` takes the dialog from open to the state. */
function state(
  id: string,
  title: string,
  kind: LiveState['kind'],
  key: PoolKey,
  steps: (page: Page) => Promise<void>,
  setup?: (page: Page) => Promise<void>,
): LiveState {
  const run = async (page: Page) => {
    await openDialog(page);
    await steps(page);
  };
  return {
    id,
    title,
    kind,
    once: true,
    reach: async ({ context, page }) => {
      await signInContext(context, account(key));
      await page.goto('/app/settings/security');
      await setup?.(page);
      await run(page);
    },
    reopen: async ({ page }) => run(page),
  };
}

const wrongPassword = 'Wrong-Pass-1!z';
const toAppCode = async (page: Page) => {
  // a 2FA account is asked for the app code straight away; a password step may come first
  if (await page.locator('#reauth-password').isVisible()) {
    await submitPassword(page, account('twofa').password);
  }
  await expect(page.locator('#reauth-app')).toBeVisible();
};
const toRecovery = async (page: Page) => {
  await toAppCode(page);
  await dialog(page)
    .getByRole('button', { name: /kodu? zapasow|backup code|recovery code/i })
    .first()
    .click();
  await expect(page.locator('#reauth-recovery')).toBeVisible();
};

export const STATES_REAUTH: LiveState[] = [
  state('c1', 'Konto z hasłem', 'L', 'plain', async (page) => {
    await expect(page.locator('#reauth-password')).toBeVisible();
  }),
  state(
    'c1n',
    'Brak połączenia',
    'L-sieć',
    'plain',
    async (page) => {
      await submitPassword(page, account('plain').password);
      await expect(page.getByTestId('reauth-offline')).toBeVisible();
    },
    async (page) => {
      await page.route('**/Identity/Reauth/Password', (r) =>
        r.abort('connectionfailed'),
      );
    },
  ),
  state(
    'c9',
    'Sprawdzanie',
    'L-sieć',
    'plain',
    async (page) => {
      await submitPassword(page, account('plain').password);
      await page.waitForTimeout(600);
    },
    async (page) => {
      await page.route(
        '**/Identity/Reauth/Password',
        () => new Promise<void>(() => undefined),
      );
    },
  ),
  state('c6', 'Błędne hasło', 'L', 'plain', async (page) => {
    await submitPassword(page, wrongPassword);
    await expect(page.getByTestId('reauth-password-error')).toContainText(/\S/);
  }),
  state('c3', 'Kod na e-mail', 'L-poczta', 'plain', async (page) => {
    await awaitCooldown('reauth:' + account('plain').email);
    await page.getByTestId('reauth-way-email').click();
    await expect(page.getByTestId('reauth-code-sent')).toBeVisible();
  }),
  state('c7', 'Błędny kod z e-maila', 'L-poczta', 'plain', async (page) => {
    await awaitCooldown('reauth:' + account('plain').email);
    await page.getByTestId('reauth-way-email').click();
    await expect(page.getByTestId('reauth-code-sent')).toBeVisible();
    await dialog(page).locator('#reauth-code').fill('000000');
    await confirmButton(page).click();
    await page.waitForTimeout(1200);
  }),
  state(
    'c4',
    'Weryfikacja dwuetapowa: kod z aplikacji',
    'L',
    'twofa',
    toAppCode,
  ),
  state('c4e', 'Zły kod z aplikacji', 'L', 'twofa', async (page) => {
    await toAppCode(page);
    await page.locator('#reauth-app').fill('000000');
    await confirmButton(page).click();
    await page.waitForTimeout(1200);
  }),
  state('c5', 'Kod zapasowy', 'L', 'twofa', toRecovery),
  state('c5e', 'Zły kod zapasowy', 'L', 'twofa', async (page) => {
    await toRecovery(page);
    await page.locator('#reauth-recovery').fill('abcd-efgh');
    await confirmButton(page).click();
    await page.waitForTimeout(1200);
  }),
  state('c5n', 'Brak telefonu i kodów', 'L', 'twofa', async (page) => {
    await toRecovery(page);
    await dialog(page)
      .getByRole('button', {
        name: /nie mam kodów|no backup|no recovery|don.t have/i,
      })
      .click();
    await expect(page.getByTestId('reauth-no-codes')).toBeVisible();
    await keyboardCycle(page);
    // the state is shown again, as it was before the keyboard proof closed it
    await openDialog(page);
    await toRecovery(page);
    await dialog(page)
      .getByRole('button', { name: /nie mam kodów|no recovery/i })
      .click();
    await expect(page.getByTestId('reauth-no-codes')).toBeVisible();
  }),
  state('c8', 'Za dużo prób (blokada)', 'L', 'plain', async (page) => {
    for (let i = 0; i < 6; i++) {
      if (await page.getByTestId('reauth-locked').isVisible()) break;
      await submitPassword(page, wrongPassword);
      await page.waitForTimeout(900);
    }
    await expect(page.getByTestId('reauth-locked')).toBeVisible();
  }),
];
