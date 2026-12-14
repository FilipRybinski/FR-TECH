import { expect, test } from '@playwright/test';

import {
  mockIdentity,
  OLDER_ADMIN_NOTIFICATION,
  USER_NOTIFICATION,
} from './support/identity-mock';

test(
  'a user opens the inbox from the bell and marks a message read',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await page.goto('/app/dashboard');
    const bell = page
      .getByRole('button', { name: /^Powiadomienia/ })
      .filter({ visible: true });
    await expect(bell).toHaveAccessibleName('Powiadomienia, nowe: 2');
    await bell.click();
    const panel = page.getByRole('dialog', { name: 'Powiadomienia' });
    await panel
      .getByRole('link', { name: 'Zobacz wszystkie komunikaty' })
      .click();

    await expect(page).toHaveURL(/\/app\/notifications$/);
    await expect(panel).toBeHidden();
    await expect(page).toHaveTitle('Skrzynka powiadomień | FR-TECH');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Skrzynka powiadomień' }),
    ).toBeVisible();
    // Newest first, full text with its line break kept.
    const cards = page.locator('[data-inbox-id]');
    await expect(cards).toHaveCount(2);
    await expect(cards.first()).toContainText(USER_NOTIFICATION.title);
    await expect(cards.nth(1)).toContainText(OLDER_ADMIN_NOTIFICATION.title);
    await expect(cards.nth(1)).toContainText('Druga linia.');

    await page
      .getByRole('button', { name: 'Nieprzeczytane', exact: true })
      .click();
    await expect(cards).toHaveCount(2);
    await page
      .getByRole('button', {
        name: `Oznacz jako przeczytane: ${USER_NOTIFICATION.title}`,
      })
      .click();
    await expect(cards).toHaveCount(1);
    await expect(
      page.getByRole('status').filter({ hasText: 'Oznaczono' }),
    ).toContainText('Oznaczono jako przeczytane');
    await expect(bell).toHaveAccessibleName('Powiadomienia, nowe: 1');
    // Focus moved to the next message, not lost.
    await expect(
      page.getByRole('button', {
        name: `Oznacz jako przeczytane: ${OLDER_ADMIN_NOTIFICATION.title}`,
      }),
    ).toBeFocused();

    await page.getByRole('button', { name: 'Wszystkie', exact: true }).click();
    await expect(cards).toHaveCount(2);
    await expect(cards.first().locator('[data-inbox-action]')).toHaveCount(0);
    await expect(cards.first()).toContainText('Przeczytane');
  },
);

test(
  'a user deletes a message with the trash icon and brings it back with "Cofnij"',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await page.goto('/app/notifications');
    const cards = page.locator('[data-inbox-id]');
    await expect(cards).toHaveCount(2);
    const bell = page
      .getByRole('button', { name: /^Powiadomienia/ })
      .filter({ visible: true });
    await expect(bell).toHaveAccessibleName('Powiadomienia, nowe: 2');

    // The eye icon is a real button with a name and a 44 px touch target.
    const eye = page.getByRole('button', {
      name: `Oznacz jako przeczytane: ${USER_NOTIFICATION.title}`,
    });
    const box = await eye.boundingBox();
    expect(box?.width).toBeGreaterThanOrEqual(44);
    expect(box?.height).toBeGreaterThanOrEqual(44);

    // Keyboard only: Tab to the trash button of the first card, Enter.
    const trash = page.getByRole('button', {
      name: `Usuń: ${USER_NOTIFICATION.title}`,
    });
    await trash.focus();
    await expect(trash).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(cards).toHaveCount(1);
    await expect(cards.first()).toContainText(OLDER_ADMIN_NOTIFICATION.title);
    const bar = page.locator('[data-inbox-undo]');
    await expect(bar).toContainText('Usunięto.');
    await expect(bell).toHaveAccessibleName('Powiadomienia, nowe: 1');
    // Focus moved to the next card, not lost.
    await expect(
      page.getByRole('button', {
        name: `Oznacz jako przeczytane: ${OLDER_ADMIN_NOTIFICATION.title}`,
      }),
    ).toBeFocused();

    await bar.getByRole('button', { name: 'Cofnij' }).click();
    await expect(cards).toHaveCount(2);
    await expect(cards.first()).toContainText(USER_NOTIFICATION.title);
    await expect(bar).toBeHidden();
    await expect(bell).toHaveAccessibleName('Powiadomienia, nowe: 2');
  },
);

test('an empty inbox explains itself', async ({ page }) => {
  await mockIdentity(page, { signedIn: true, emptyInbox: true });
  await page.goto('/app/notifications');
  await expect(page.getByText('Nie masz jeszcze komunikatów')).toBeVisible();
  await page
    .getByRole('button', { name: 'Nieprzeczytane', exact: true })
    .click();
  await expect(page.getByText('Wszystko przeczytane')).toBeVisible();
  await expect(
    page.getByText('Nie masz nieprzeczytanych komunikatów.'),
  ).toBeVisible();
  await expect(
    page.getByRole('button', { name: 'Pokaż wszystkie', exact: true }),
  ).toBeVisible();
});

test('a guest cannot open the inbox', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/app/notifications');
  await expect(page).toHaveURL(/\/login/);
});
