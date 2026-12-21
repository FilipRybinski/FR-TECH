import { expect, test } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';
import { EVENT_ID, GUEST_CODE, mockPhotoDrop } from './support/photo-drop-mock';

const PHOTO = {
  name: 'IMG_0001.jpg',
  mimeType: 'image/jpeg',
  buffer: Buffer.alloc(64 * 1024, 7),
};

test(
  'the organizer creates an event: cloud, folder, connection test, rules',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await mockPhotoDrop(page);
    await page.goto('/app/photo-drop');
    await page.getByRole('link', { name: 'Utwórz zbiórkę' }).click();
    await expect(page).toHaveURL(/\/app\/photo-drop\/new/);

    await page.getByLabel('Nazwa zbiórki').fill('Wesele Ani i Tomka');
    await page.getByRole('button', { name: 'Dalej: podłącz dysk' }).click();

    // Fake Google: the consent screen comes straight back with the connection.
    await page.getByRole('button', { name: 'Połącz Dysk Google' }).click();
    await expect(page.getByText('Połączono z ala@gmail.com')).toBeVisible();
    const next = page.getByRole('button', { name: 'Dalej: zasady' });
    await expect(next).toBeDisabled();

    await page.getByRole('button', { name: 'Zapisz folder' }).click();
    await page.getByRole('button', { name: 'Sprawdź połączenie' }).click();
    await expect(page.getByText('Test udany.')).toBeVisible();
    await expect(next).toBeEnabled();
    await next.click();

    await page.getByRole('button', { name: 'Utwórz zbiórkę' }).click();
    await expect(
      page.getByRole('heading', { name: 'Zbiórka jest gotowa' }),
    ).toBeVisible();
    await expect(page.locator('input[readonly]').first()).toHaveValue(
      new RegExp(`/e/${GUEST_CODE}$`),
    );
  },
);

test('the share view is its own route and a missing event shows the denied state', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { withEvent: true });
  await page.goto(`/app/photo-drop/${EVENT_ID}/share`);
  await expect(
    page.getByRole('heading', { level: 1, name: 'Link dla gości' }),
  ).toBeVisible();
  await expect(page.locator('input[readonly]').first()).toHaveValue(
    new RegExp(`/e/${GUEST_CODE}$`),
  );

  await mockPhotoDrop(page);
  await page.goto(`/app/photo-drop/${EVENT_ID}/share`);
  await expect(
    page.getByRole('heading', {
      level: 1,
      name: 'Nie masz dostępu do tego widoku',
    }),
  ).toBeVisible();
});

test('an organizer can return from collection screens without browser history', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { withEvent: true });

  for (const screen of ['edit', 'connect', 'poster']) {
    await page.goto(`/app/photo-drop/${EVENT_ID}/${screen}`);
    await page
      .getByRole('link', { name: 'Wróć do szczegółów zbiórki' })
      .click();
    await expect(page).toHaveURL(new RegExp(`/app/photo-drop/${EVENT_ID}$`));
  }

  await page.getByRole('link', { name: 'Wróć do listy' }).click();
  await expect(page).toHaveURL(/\/app\/photo-drop\?status=active$/);

  await page.goto('/app/photo-drop/clouds');
  await page.getByRole('link', { name: 'Wróć do listy' }).click();
  await expect(page).toHaveURL(/\/app\/photo-drop$/);
});

const REMINDER = /Przypomnij mi e-mailem 24 h przed końcem zbiórki/;
const IN_TEN_DAYS = new Date(
  Date.now() + 10 * 24 * 60 * 60 * 1000,
).toISOString();

test('the organizer switches the end reminder on and off, one explicit click each', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { withEvent: true, closesAt: IN_TEN_DAYS });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);

  const reminder = page.getByRole('switch', { name: REMINDER });
  await expect(reminder).toHaveAttribute('aria-checked', 'false');
  await expect(page.getByText('adres Twojego konta')).toBeVisible();

  await reminder.click();
  await expect(reminder).toHaveAttribute('aria-checked', 'true');
  await expect(page.getByText(/Wyślemy .*czas polski, CES?T/)).toBeVisible();
  await expect(reminder).toBeFocused();

  await reminder.click();
  await expect(reminder).toHaveAttribute('aria-checked', 'false');
  await expect(page.getByText('Przypomnienie wyłączone.')).toBeVisible();
});

test('the end reminder is unavailable without an end date', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { withEvent: true });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);

  await expect(page.getByRole('switch', { name: REMINDER })).toHaveAttribute(
    'aria-disabled',
    'true',
  );
  await expect(
    page.getByText('Ustaw datę zakończenia, aby włączyć przypomnienie'),
  ).toBeVisible();
});

test('a conflict on the end reminder is announced and the switch stays off', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, {
    withEvent: true,
    closesAt: IN_TEN_DAYS,
    reminderConflict: true,
  });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);

  const reminder = page.getByRole('switch', { name: REMINDER });
  await reminder.click();
  await expect(page.getByRole('alert')).toContainText(
    'Nie można włączyć przypomnienia',
  );
  await expect(reminder).toHaveAttribute('aria-checked', 'false');
});

test('a guest sends a photo straight to the fake cloud', async ({ page }) => {
  await mockIdentity(page);
  const cloud = await mockPhotoDrop(page);
  await page.goto(`/e/${GUEST_CODE}`);
  await expect(page).toHaveTitle('Dodaj zdjęcia | FR-TECH');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Wesele Ani i Tomka',
  );
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute(
    'content',
    /noindex/,
  );
  // No app navbar and no bell on the guest page (D8).
  await expect(page.getByRole('button', { name: /Powiadomienia/ })).toHaveCount(
    0,
  );

  await page.getByLabel(/Twoje imię/).fill('Kasia');
  await page
    .locator('input[type="file"][multiple]')
    .first()
    .setInputFiles(PHOTO);
  await expect(page.getByText('Wysłano ✓')).toBeVisible();
  expect(cloud.received()).toBe(PHOTO.buffer.length);

  await page
    .getByRole('button', { name: 'Gotowe – pokaż podsumowanie' })
    .click();
  await expect(
    page.getByRole('heading', { name: 'Dziękujemy, Kasia!' }),
  ).toBeVisible();
  await expect(
    page.getByText('Wysłano 1 z 50 możliwych z tego urządzenia.'),
  ).toBeVisible();
});

test(
  'after the organizer closes the event guests see "Zbiórka zakończona"',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await mockPhotoDrop(page, { withEvent: true });
    await page.goto(`/app/photo-drop/${EVENT_ID}`);
    await page.getByRole('button', { name: 'Zamknij zbiórkę' }).click();
    const dialog = page.getByRole('dialog', { name: 'Zakończyć zbiórkę?' });
    await dialog.getByRole('button', { name: 'Zamknij', exact: true }).click();
    await expect(
      page.getByText(/Link i kod QR nie działają – goście widzą/),
    ).toBeVisible();

    await page.goto(`/e/${GUEST_CODE}`);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Zbiórka zakończona',
    );
    await expect(page.getByText('Wesele Ani i Tomka')).toBeVisible();
  },
);

test(
  'a pin in the sidebar adds the tile; the tile menu moves it from the keyboard',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await mockPhotoDrop(page, { withEvent: true });
    await page.goto('/app/dashboard');
    await expect(
      page.getByText('Twój pulpit jest jeszcze pusty'),
    ).toBeVisible();

    const pin = page.getByRole('button', {
      name: 'Przypnij do pulpitu: Zbiórka zdjęć',
    });
    await pin.click();
    await expect(
      page.getByRole('button', { name: 'Odepnij z pulpitu: Zbiórka zdjęć' }),
    ).toHaveAttribute('aria-pressed', 'true');
    const grid = page.getByRole('list', { name: 'Kafelki pulpitu' });
    await expect(
      grid.getByRole('heading', { name: 'Zbiórka zdjęć' }),
    ).toBeVisible();

    const menuButton = grid.getByRole('button', {
      name: 'Opcje kafelka: Zbiórka zdjęć',
    });
    await menuButton.focus();
    await page.keyboard.press('Enter');
    await page.getByRole('button', { name: 'W prawo' }).press('Enter');
    await expect(page.locator('main p[aria-live="polite"]')).toHaveText(
      'Przeniesiono kafelek Zbiórka zdjęć: kolumna 2, wiersz 1.',
    );

    await page.getByRole('button', { name: '2×2' }).click();
    await expect(grid.getByText('aktywne zbiórki')).toBeVisible();
  },
);
