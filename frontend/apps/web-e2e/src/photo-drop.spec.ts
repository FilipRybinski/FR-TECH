import { expect, test } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';
import { EVENT_ID, GUEST_CODE, mockPhotoDrop } from './support/photo-drop-mock';

const IMAGE_REQUEST = /\/uploads\/[^/]+\/(thumbnail|preview)$/;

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
    await page.getByRole('button', { name: 'Utwórz zbiórkę' }).click();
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

test('at 768 px the photo drop gives the menu as a drawer and the content at least 700 px', async ({
  page,
}) => {
  await page.setViewportSize({ width: 768, height: 900 });
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { withEvent: true });
  await page.goto('/app/photo-drop');
  await expect(page.getByRole('button', { name: 'Otwórz menu' })).toBeVisible();
  await expect(page.getByRole('complementary')).toBeHidden();
  const width = await page.locator('#main').evaluate((el) => el.clientWidth);
  expect(width).toBeGreaterThanOrEqual(700);
});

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

  await page.getByRole('link', { name: 'Wszystkie wydarzenia' }).click();
  await expect(page).toHaveURL(/\/app\/photo-drop(\?.*)?$/);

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
  await expect(page.getByText('1 / 1 plików wysłanych')).toBeVisible();
  await expect(
    page.getByRole('heading', { name: 'Zdjęcia zostały wysłane' }),
  ).toBeVisible();
  await expect(page.getByText(PHOTO.name)).toBeVisible();
  // The guest sees file names only, never the photos (no images in the queue).
  await expect(page.locator('main img')).toHaveCount(0);
  expect(cloud.received()).toBe(PHOTO.buffer.length);
  await expect(
    page.getByText('Dodaj kolejne pliki', { exact: false }),
  ).toBeVisible();
});

test(
  'after the organizer closes the event guests see "Zbiórka zamknięta"',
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
      'Zbiórka zamknięta',
    );
    await expect(page.getByText('Wesele Ani i Tomka')).toBeVisible();
  },
);

test('a guest asks for the PIN: a wrong one is announced, the right one opens the drop zone', async ({
  page,
}) => {
  await mockIdentity(page);
  const cloud = await mockPhotoDrop(page, { pin: '123456' });
  await page.goto(`/e/${GUEST_CODE}`);
  await expect(page.getByText('Podaj PIN zbiórki')).toBeVisible();
  await expect(page.getByText('Wybierz pliki')).toHaveCount(0);

  const pin = page.getByLabel(/PIN \(4–6 cyfr\)/);
  await expect(pin).toHaveAttribute('autocomplete', 'one-time-code');
  await pin.fill('111111');
  await page.getByRole('button', { name: 'Odblokuj zbiórkę' }).click();
  const alert = page
    .getByRole('alert')
    .filter({ hasText: 'Ten PIN jest nieprawidłowy' });
  await expect(alert).toContainText('Pozostałe próby: 4.');
  await expect(pin).toHaveAttribute('aria-describedby', /.+/);
  await expect(pin).toBeFocused();

  await pin.fill('123456');
  await page.getByRole('button', { name: 'Odblokuj zbiórkę' }).click();
  await expect(page.getByText('Wybierz pliki').first()).toBeVisible();
  expect(cloud.pinAttempts()).toEqual(['111111', '123456']);
});

test('after too many wrong PINs the guest reads how long to wait', async ({
  page,
}) => {
  await mockIdentity(page);
  await mockPhotoDrop(page, { pin: '123456', lockSeconds: 30 });
  await page.goto(`/e/${GUEST_CODE}`);
  const pin = page.getByLabel(/PIN \(4–6 cyfr\)/);
  for (let i = 0; i < 6; i++) {
    await pin.fill('000000');
    await page.getByRole('button', { name: 'Odblokuj zbiórkę' }).click();
    await expect(page.getByRole('alert').first()).toBeVisible();
  }
  await expect(page.getByRole('alert').first()).toContainText('30');
});

test('a guest who goes offline during an upload sees the pause', async ({
  page,
  context,
}) => {
  await mockIdentity(page);
  await mockPhotoDrop(page);
  // The upload hangs, so the connection is lost while the file is on its way.
  await page.route('**/PhotoDrop/dev/fake-storage/session-1', () => undefined);
  await page.goto(`/e/${GUEST_CODE}`);
  await page
    .locator('input[type="file"][multiple]')
    .first()
    .setInputFiles(PHOTO);
  await expect(page.getByText('0 / 1 plików wysłanych')).toBeVisible();

  await context.setOffline(true);
  await expect(
    page.getByRole('heading', { name: 'Wysyłanie wstrzymane' }),
  ).toBeVisible();
  await expect(
    page.getByRole('status').filter({ hasText: 'Brak internetu' }),
  ).toBeVisible();
  await expect(page.getByText(PHOTO.name)).toBeVisible();
  await context.setOffline(false);
});

test('P6: a wizard without a name keeps the focus on the first error', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page);
  await page.goto('/app/photo-drop/new');
  await page.getByRole('button', { name: 'Dalej: podłącz dysk' }).click();
  const name = page.getByLabel('Nazwa zbiórki');
  await expect(page.getByText('Wpisz nazwę zbiórki.')).toBeVisible();
  await expect(name).toBeFocused();
  await expect(name).toHaveAttribute('aria-invalid', 'true');
});

test(
  'changing the saved folder asks for a new save and a new connection test',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await mockPhotoDrop(page);
    await page.goto('/app/photo-drop/new');
    await page.getByLabel('Nazwa zbiórki').fill('Wesele Ani i Tomka');
    await page.getByRole('button', { name: 'Dalej: podłącz dysk' }).click();
    await page.getByRole('button', { name: 'Połącz Dysk Google' }).click();
    await page.getByRole('button', { name: 'Zapisz folder' }).click();
    await page.getByRole('button', { name: 'Sprawdź połączenie' }).click();
    await expect(page.getByText('Test udany.')).toBeVisible();
    const next = page.getByRole('button', { name: 'Dalej: zasady' });
    await expect(next).toBeEnabled();

    await page.getByLabel('Nazwa nowego folderu').fill('Inny folder');
    await expect(next).toBeDisabled();
    await expect(page.getByText('Test udany.')).toHaveCount(0);
    await expect(
      page.getByText(
        'Zapisanie folderu jest wymagane przed testem połączenia.',
      ),
    ).toBeVisible();

    await page.getByRole('button', { name: 'Zapisz folder' }).click();
    await page
      .getByRole('button', { name: /Sprawdź (połączenie|ponownie)/ })
      .click();
    await expect(page.getByText('Test udany.')).toBeVisible();
    await expect(next).toBeEnabled();
  },
);

const LISTED = [
  { name: 'Wesele Ani i Tomka', status: 'active' as const },
  { name: 'Urodziny Zosi', status: 'active' as const },
  { name: 'Chrzest Leona', status: 'closed' as const },
];

test('the events list keeps filter, search and view in the URL', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { listed: LISTED });
  await page.goto('/app/photo-drop');
  await expect(page.getByText('Wesele Ani i Tomka').first()).toBeVisible();
  await expect(
    page.getByText('Chrzest Leona').locator('visible=true').first(),
  ).toBeVisible();

  const filters = page.getByRole('group', { name: 'Status wydarzenia' });
  await filters.getByRole('button', { name: 'Zakończone' }).click();
  await expect(page).toHaveURL(/status=ended/);
  await expect(
    page.getByText('Chrzest Leona').locator('visible=true').first(),
  ).toBeVisible();
  await expect(page.getByText('Urodziny Zosi')).toHaveCount(0);
  await expect(
    filters.getByRole('button', { name: 'Zakończone' }),
  ).toHaveAttribute('aria-pressed', 'true');

  const views = page.getByRole('group', { name: 'Widok wydarzeń' });
  await views.getByRole('button', { name: 'Lista' }).click();
  await expect(page).toHaveURL(/view=list/);

  await page.reload();
  await expect(page).toHaveURL(/status=ended/);
  await expect(page).toHaveURL(/view=list/);
  await expect(
    page.getByRole('group', { name: 'Widok wydarzeń' }).getByRole('button', {
      name: 'Lista',
    }),
  ).toHaveAttribute('aria-pressed', 'true');
  await expect(
    page.getByText('Chrzest Leona').locator('visible=true').first(),
  ).toBeVisible();
});

test('P2: an empty search result explains itself and both ways out work', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { listed: LISTED });
  await page.goto('/app/photo-drop?status=all&q=nic-takiego');
  await expect(page.getByText('Brak pasujących wydarzeń')).toBeVisible();
  await page.getByRole('button', { name: 'Wyczyść wyszukiwanie' }).click();
  await expect(page).not.toHaveURL(/q=/);
  await expect(page.getByText('Wesele Ani i Tomka').first()).toBeVisible();

  await mockPhotoDrop(page, { listed: [LISTED[0], LISTED[1]] });
  await page.goto('/app/photo-drop?status=ended');
  await expect(page.getByText('Brak pasujących wydarzeń')).toBeVisible();
  await page
    .getByRole('button', { name: 'Pokaż wszystkie', exact: true })
    .click();
  await expect(page).toHaveURL(/status=all/);
  await expect(page.getByText('Wesele Ani i Tomka').first()).toBeVisible();
});

test('the gallery selects photos, confirms the delete and reports a partial result', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  const mock = await mockPhotoDrop(page, {
    withEvent: true,
    uploads: 4,
    partialDelete: true,
  });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);
  await expect(
    page.getByRole('heading', { name: 'Zdjęcia gości' }),
  ).toBeVisible();

  const views = page.getByRole('group', { name: 'Widok zdjęć' });
  await views.getByRole('button', { name: 'Lista' }).click();
  await views.getByRole('button', { name: 'Siatka', exact: true }).click();

  await page.getByRole('button', { name: 'Zaznacz', exact: true }).click();
  await page
    .getByRole('checkbox', { name: 'Zaznacz zdjęcie: IMG_0001.jpg' })
    .check();
  await page
    .getByRole('checkbox', { name: 'Zaznacz zdjęcie: IMG_0002.jpg' })
    .check();
  await expect(page.getByText('Zaznaczone: 2').first()).toBeVisible();

  await page.getByRole('button', { name: 'Usuń', exact: true }).click();
  const dialog = page.getByRole('dialog', {
    name: 'Usunąć zaznaczone zdjęcia?',
  });
  await expect(dialog).toBeVisible();
  await dialog.getByRole('button', { name: 'Anuluj' }).click();
  await expect(dialog).toBeHidden();
  expect(mock.deleted()).toEqual([]);

  await page.getByRole('button', { name: 'Usuń', exact: true }).click();
  await dialog.getByRole('button', { name: 'Usuń zdjęcia' }).click();
  await expect(page.getByRole('alert')).toContainText(
    'Usunięto 1 z 2. Pozostałe zostały zaznaczone, spróbuj ponownie.',
  );
  expect(mock.deleted()).toHaveLength(1);
  await expect(page.getByText('Zaznaczone: 1').first()).toBeVisible();
});

test('the photo viewer works from the keyboard and gives the focus back', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page, { withEvent: true, uploads: 3 });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);

  const tile = page.getByRole('button', {
    name: 'Otwórz podgląd: IMG_0002.jpg',
  });
  await tile.focus();
  await page.keyboard.press('Enter');
  const viewer = page.getByRole('dialog');
  await expect(viewer).toBeVisible();
  await expect(viewer.getByText('2 / 3')).toBeVisible();

  await page.keyboard.press('ArrowRight');
  await expect(viewer.getByText('3 / 3')).toBeVisible();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('ArrowLeft');
  await expect(viewer.getByText('1 / 3')).toBeVisible();

  await page.keyboard.press('+');
  await expect(viewer.locator('img')).toHaveAttribute('style', /width: 150%/);
  await page.keyboard.press('-');
  await expect(viewer.locator('img')).toHaveAttribute('style', /width: 100%/);

  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(
    page.getByRole('button', { name: 'Otwórz podgląd: IMG_0002.jpg' }),
  ).toBeFocused();
});

test('a closed event shows no photos and asks for no thumbnails or previews', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  const mock = await mockPhotoDrop(page, { closed: true, uploads: 3 });
  const images: string[] = [];
  page.on('request', (r) => {
    if (IMAGE_REQUEST.test(new URL(r.url()).pathname)) images.push(r.url());
  });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);
  await expect(
    page.getByText('Zdjęcia są dostępne w folderze właściciela w chmurze.'),
  ).toBeVisible();
  expect(images).toEqual([]);
  expect(mock.imageRequests()).toBe(0);
});

test('an event the owner cannot access shows the denied state and asks for no images', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  const mock = await mockPhotoDrop(page, { denied: true, uploads: 3 });
  const images: string[] = [];
  page.on('request', (r) => {
    if (IMAGE_REQUEST.test(new URL(r.url()).pathname)) images.push(r.url());
  });
  await page.goto(`/app/photo-drop/${EVENT_ID}`);
  await expect(
    page.getByRole('heading', {
      level: 1,
      name: 'Nie masz dostępu do tego widoku',
    }),
  ).toBeVisible();
  expect(images).toEqual([]);
  expect(mock.imageRequests()).toBe(0);
});

test.describe('editing a collection', () => {
  test('a small edit saves at once, without the review', async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    const mock = await mockPhotoDrop(page, { withEvent: true });
    await page.goto(`/app/photo-drop/${EVENT_ID}/edit`);

    const save = page.getByRole('button', { name: 'Zapisz zmiany' });
    await expect(save).toBeDisabled();
    await page.getByLabel('Nazwa zbiórki').fill('Wesele Ani i Tomka 2');
    await expect(
      page.getByRole('status').filter({ hasText: 'Zmiany: 1' }),
    ).toBeVisible();
    await save.click();

    await expect(page.getByText('Zmiany zapisane.')).toBeVisible();
    expect(mock.updates()).toHaveLength(1);
  });

  test('a heavy edit (a PIN) shows the review first and saves only after confirming', async ({
    page,
  }) => {
    await mockIdentity(page, { signedIn: true });
    const mock = await mockPhotoDrop(page, { withEvent: true });
    await page.goto(`/app/photo-drop/${EVENT_ID}/edit`);

    await page.getByRole('radio', { name: /Wymagaj PIN-u/ }).click();
    await page.keyboard.press('Tab');
    await page.getByLabel('PIN (4–6 cyfr)').first().focus();
    await page.keyboard.type('4821');
    await expect(page.getByText('część wymaga potwierdzenia')).toBeVisible();
    await page.getByRole('button', { name: 'Zapisz zmiany' }).click();

    const review = page.getByRole('dialog', {
      name: 'Przejrzyj zmiany przed zapisem',
    });
    await expect(review).toBeVisible();
    expect(mock.updates()).toHaveLength(0);
    await review.getByRole('button', { name: 'Wróć do edycji' }).click();
    expect(mock.updates()).toHaveLength(0);

    await expect(review).toBeHidden();
    await page.getByRole('button', { name: 'Zapisz zmiany' }).click();
    await expect(review).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(review).toBeHidden();
    await expect(
      page.getByRole('button', { name: 'Zapisz zmiany' }),
    ).toBeFocused();
    await page.getByRole('button', { name: 'Zapisz zmiany' }).click();
    await review.getByRole('button', { name: 'Zapisz zmiany' }).click();
    await expect(page.getByText('Zmiany zapisane.')).toBeVisible();
    expect(JSON.stringify(mock.updates()[0])).toContain('"pin":"4821"');
  });

  test('leaving with unsaved changes asks first', async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await mockPhotoDrop(page, { withEvent: true });
    await page.goto(`/app/photo-drop/${EVENT_ID}/edit`);

    await page.getByLabel('Nazwa zbiórki').fill('Inna nazwa');
    await page
      .getByRole('link', { name: 'Wróć do szczegółów zbiórki' })
      .click();
    const ask = page.getByRole('dialog', { name: 'Masz niezapisane zmiany' });
    await expect(ask).toBeVisible();
    await ask.getByRole('button', { name: 'Zostań na stronie' }).click();
    await expect(page).toHaveURL(/\/edit$/);

    await page
      .getByRole('link', { name: 'Wróć do szczegółów zbiórki' })
      .click();
    await page.getByRole('button', { name: 'Odrzuć i wyjdź' }).click();
    await expect(page).toHaveURL(new RegExp(`/app/photo-drop/${EVENT_ID}$`));
  });

  test('an archived collection is read-only and can be restored', async ({
    page,
  }) => {
    await mockIdentity(page, { signedIn: true });
    await mockPhotoDrop(page, { archived: true });
    await page.goto(`/app/photo-drop/${EVENT_ID}/edit`);

    await expect(page.getByLabel('Nazwa zbiórki')).toHaveCount(0);
    await expect(
      page.getByRole('button', { name: 'Przywróć z archiwum' }),
    ).toBeVisible();
  });

  test('the drive section offers the change of drive or folder', async ({
    page,
  }) => {
    await mockIdentity(page, { signedIn: true });
    await mockPhotoDrop(page, { withEvent: true });
    await page.goto(`/app/photo-drop/${EVENT_ID}/edit`);

    await expect(page.getByText('Połączono', { exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Zmień dysk lub folder' }).click();
    await expect(page).toHaveURL(/\/connect$/);
    await expect(
      page.getByRole('heading', {
        name: 'Co się stanie po zmianie dysku lub folderu',
      }),
    ).toBeVisible();
  });
});
