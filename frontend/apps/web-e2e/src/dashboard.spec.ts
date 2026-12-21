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

// ---- pulpit: edit mode (PLAN-PULPIT.md)

async function startEditing(page: Page) {
  await page.goto('/app/dashboard');
  await page.getByRole('button', { name: 'Edytuj pulpit' }).click();
  const panel = page.getByTestId('tile-panel');
  await expect(panel).toBeVisible();
  // The panel slides in (clip-path); it takes no pointer before that ends.
  await panel.evaluate((el) =>
    Promise.all(el.getAnimations().map((animation) => animation.finished)),
  );
}

/** Real mouse drag with several moves (the grid needs 6 px before it starts). */
async function drag(
  page: Page,
  from: { x: number; y: number },
  to: { x: number; y: number },
) {
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(from.x + 10, from.y + 10, { steps: 3 });
  await page.mouse.move(to.x, to.y, { steps: 8 });
  await page.mouse.up();
}

async function center(locator: ReturnType<Page['locator']>) {
  const box = await locator.boundingBox();
  if (!box) throw new Error('not visible');
  return { x: box.x + box.width / 2, y: box.y + box.height / 2, box };
}

test(
  'edit mode: panel, "+" adds a tile, arrows move it, "Cofnij" undoes, "Gotowe" ends',
  { tag: '@desktop' },
  async ({ page }) => {
    await startEditing(page);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Pulpit');
    await expect(page.getByRole('button', { name: 'Cofnij' })).toBeDisabled();
    await expect(
      page.getByRole('button', { name: 'Zamknij panel' }),
    ).toBeFocused();

    await page
      .getByRole('button', { name: 'Dodaj: Zbiórka zdjęć', exact: true })
      .click();
    const move = page.getByRole('button', {
      name: 'Przeciągnij: Zbiórka zdjęć',
    });
    await expect(move).toBeFocused();
    await expect(
      page.getByRole('button', { name: 'Na pulpicie: Zbiórka zdjęć' }).first(),
    ).toBeDisabled();
    await expect(page.getByRole('button', { name: 'Cofnij' })).toBeEnabled();

    await move.press('ArrowDown');
    await expect(page.getByText('Przeniesiono: Zbiórka zdjęć.')).toBeAttached();

    await page.getByRole('button', { name: 'Cofnij' }).click();
    await expect(page.getByText('Cofnięto ostatnią zmianę.')).toBeAttached();
    await page.getByRole('button', { name: 'Cofnij' }).click();
    await expect(
      page.getByRole('button', { name: 'Przeciągnij: Zbiórka zdjęć' }),
    ).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Gotowe' })).toBeFocused();

    await page.getByRole('button', { name: 'Gotowe' }).click();
    await expect(page.getByTestId('tile-panel')).toHaveCount(0);
    await expect(
      page.getByRole('button', { name: 'Edytuj pulpit' }),
    ).toBeFocused();
  },
);

test(
  'edit mode: a tile dragged from the panel lands where it is dropped and survives a reload',
  { tag: '@desktop' },
  async ({ page }) => {
    await startEditing(page);
    const row = page.getByRole('button', {
      name: 'Przeciągnij lub dodaj: Zbiórka zdjęć',
    });
    const cell = page.locator('app-tile-grid .cell').nth(5); // second row, second column
    const target = await center(cell);
    await drag(page, await center(row), target);
    const move = page.getByRole('button', {
      name: 'Przeciągnij: Zbiórka zdjęć',
    });
    await expect(move).toBeVisible();
    const item = page.locator('[role="listitem"][data-module="photo-drop"]');
    const box = await item.boundingBox();
    const cellBox = await cell.boundingBox();
    expect(Math.abs((box?.x ?? 0) - (cellBox?.x ?? 99))).toBeLessThan(40);
    await page.getByRole('button', { name: 'Gotowe' }).click();

    await page.reload();
    await expect(
      page.locator('[role="listitem"][data-module="photo-drop"]'),
    ).toBeVisible();
  },
);

test(
  'edit mode: the corner handle resizes, Escape cancels a drag',
  { tag: '@desktop' },
  async ({ page }) => {
    await startEditing(page);
    await page
      .getByRole('button', { name: 'Dodaj: Zbiórka zdjęć', exact: true })
      .click();
    const item = page.locator('[role="listitem"][data-module="photo-drop"]');
    const before = await item.boundingBox();
    const corner = page.getByRole('button', {
      name: 'Rozciągnij: Zbiórka zdjęć',
    });
    const from = await center(corner);
    await drag(page, from, { x: from.x, y: from.y + 170 });
    const after = await item.boundingBox();
    expect(after?.height ?? 0).toBeGreaterThan((before?.height ?? 0) + 100);

    const move = page.getByRole('button', {
      name: 'Przeciągnij: Zbiórka zdjęć',
    });
    const start = await center(move);
    await page.mouse.move(start.x, start.y);
    await page.mouse.down();
    await page.mouse.move(start.x + 150, start.y + 20, { steps: 6 });
    await page.keyboard.press('Escape');
    await page.mouse.up();
    await expect(page.getByText('Anulowano przeciąganie.')).toBeAttached();
    const same = await item.boundingBox();
    expect(same?.x).toBe(after?.x);
  },
);

test(
  'edit mode: a click on the move handle opens "Przesuń" (no drag needed)',
  { tag: '@desktop' },
  async ({ page }) => {
    await startEditing(page);
    await page
      .getByRole('button', { name: 'Dodaj: Zbiórka zdjęć', exact: true })
      .click();
    await page
      .getByRole('button', { name: 'Przeciągnij: Zbiórka zdjęć' })
      .click();
    const menu = page.getByTestId('handle-menu');
    await expect(menu).toBeVisible();
    await menu.getByRole('button', { name: 'W prawo' }).click();
    await expect(page.getByText('Przeniesiono: Zbiórka zdjęć.')).toBeAttached();
    await page.keyboard.press('Escape');
    await expect(menu).toHaveCount(0);
    await expect(page.getByTestId('tile-panel')).toBeVisible();
  },
);

for (const width of [320, 768, 1280]) {
  test(`edit mode at ${width} px has no horizontal scroll and the panel in the right place`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 900 });
    await startEditing(page);
    await page
      .getByRole('button', { name: 'Dodaj: Zbiórka zdjęć', exact: true })
      .click();
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - window.innerWidth,
    );
    expect(overflow).toBeLessThanOrEqual(0);
    const panel = await page.getByTestId('tile-panel').boundingBox();
    const grid = await page.getByTestId('board-wrap').boundingBox();
    if (width === 1280) {
      expect(panel?.x ?? 0).toBeGreaterThan(
        (grid?.x ?? 0) + (grid?.width ?? 0) - 2,
      );
    } else {
      expect(panel?.y ?? 0).toBeGreaterThan(
        (grid?.y ?? 0) + (grid?.height ?? 0) - 2,
      );
    }
  });
}
