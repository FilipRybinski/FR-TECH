/* eslint-disable playwright/no-standalone-expect -- state steps run inside the matrix test */
import { expect } from '@playwright/test';
import { resetLink, fillNewPassword } from './support/flows';
import { poolPlain, updatePassword } from './support/pool';
import { type LiveState } from './support/types';

const PASSWORDS = ['Reset-Pass-2!y', 'Reset-Pass-3!w'];
let used = '';

/** a9 completes a real reset on the plain account (its stored password changes); a10 opens the link that is now spent. */
export const STATES_RESET: LiveState[] = [
  {
    id: 'a9',
    title: 'Hasło zmienione',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      const account = await poolPlain('plain', 'plain');
      const DONE = PASSWORDS.find((p) => p !== account.password) as string;
      used = await resetLink(account);
      await page.goto(used);
      await expect(page.locator('#reset-password')).toBeVisible();
      await fillNewPassword(page, DONE);
      await page
        .getByRole('button', { name: /Zmień hasło|Change password/i })
        .click();
      await expect(
        page.getByRole('heading', {
          name: /Hasło zostało zmienione|Password (has been )?changed/i,
        }),
      ).toBeVisible();
      updatePassword('plain', DONE);
    },
  },
  {
    id: 'a10',
    title: 'Link wygasł lub był użyty',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await page.goto(used);
      await page.waitForTimeout(1500);
    },
  },
];
