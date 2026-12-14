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

test(
  'a keyboard user reaches "Cofnij" with Tab right after deleting and undoes it in time',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await page.goto('/app/notifications');
    const cards = page.locator('[data-inbox-id]');
    await expect(cards).toHaveCount(2);

    const trash = page.getByRole('button', {
      name: `Usuń: ${USER_NOTIFICATION.title}`,
    });
    await trash.focus();
    await page.keyboard.press('Enter');
    await expect(cards).toHaveCount(1);
    const undo = page
      .locator('[data-inbox-undo]')
      .getByRole('button', { name: 'Cofnij' });
    await expect(undo).toBeVisible();

    // Focus is on the eye of the next card; the bar is two Tab stops away
    // (the card's trash button, then "Cofnij").
    await expect(
      page.getByRole('button', {
        name: `Oznacz jako przeczytane: ${OLDER_ADMIN_NOTIFICATION.title}`,
      }),
    ).toBeFocused();
    await page.keyboard.press('Tab');
    await page.keyboard.press('Tab');
    await expect(undo).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(cards).toHaveCount(2);
    await expect(cards.first()).toContainText(USER_NOTIFICATION.title);
    await expect(page.locator('[data-inbox-undo]')).toBeHidden();
  },
);

test('the inbox fits a 320 px wide screen and keeps 44 px buttons', async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 640 });
  await mockIdentity(page, { signedIn: true });
  await page.goto('/app/notifications');
  const cards = page.locator('[data-inbox-id]');
  await expect(cards).toHaveCount(2);

  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - window.innerWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);

  for (const name of [
    `Oznacz jako przeczytane: ${USER_NOTIFICATION.title}`,
    `Usuń: ${USER_NOTIFICATION.title}`,
  ]) {
    const button = page.getByRole('button', { name });
    // The label is on screen, not in a tooltip.
    await expect(button).toBeVisible();
    const box = await button.boundingBox();
    expect(box?.height).toBeGreaterThanOrEqual(44);
    expect(box?.width).toBeGreaterThanOrEqual(44);
    expect((box?.x ?? 0) + (box?.width ?? 0)).toBeLessThanOrEqual(320);
    expect(box?.x ?? -1).toBeGreaterThanOrEqual(0);
  }

  await page
    .getByRole('button', { name: `Usuń: ${USER_NOTIFICATION.title}` })
    .click();
  const bar = page.locator('[data-inbox-undo]');
  await expect(bar).toBeVisible();
  const barBox = await bar.boundingBox();
  expect(barBox?.x ?? -1).toBeGreaterThanOrEqual(0);
  expect((barBox?.x ?? 0) + (barBox?.width ?? 0)).toBeLessThanOrEqual(320);
});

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
