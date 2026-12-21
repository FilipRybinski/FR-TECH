import { expect, type Page, type Route, test } from '@playwright/test';

import type {
  AdminUserDto,
  AdminUserListItemDto,
  AdminUserPageDto,
  AuditPageDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';
import type { SentPageDto } from '@fr-tech/shared/util-api-contracts/notification/types';

import { mockIdentity, TEST_USER } from './support/identity-mock';

const json = (route: Route, status: number, body: unknown) =>
  route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });

const ANNA: AdminUserListItemDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000002',
  email: 'anna@example.pl',
  role: 'User',
  status: 'active',
  deniedModules: [],
  createdAt: '2026-12-01T10:00:00Z',
  lastSeenAt: null,
  deletedAt: null,
  purgeAt: null,
  deletedBySelf: false,
  twoFactorEnabled: false,
};

const ANNA_DETAIL: AdminUserDto = {
  ...ANNA,
  emailConfirmedAt: '2026-12-01T10:05:00Z',
  lastSignInAt: null,
  termsAcceptedAt: '2026-12-01T10:00:00Z',
  termsVersion: '1',
  preferences: { language: 'pl', emailNotifications: true },
  block: null,
  deactivatedAt: null,
};

/** The signed-in user is an administrator; the admin API answers. */
async function mockAdmin(
  page: Page,
  role: 'User' | 'Administrator' = 'Administrator',
) {
  await mockIdentity(page, { signedIn: true });
  await page.route('**/Identity/IsAuthorized', (route) =>
    json(route, 200, { ...TEST_USER, role, deniedModules: [] }),
  );
  await page.route(/\/Identity\/admin\/users(\?.*)?$/, (route) =>
    json(route, 200, {
      items: [ANNA],
      nextCursor: null,
      total: 1,
      counts: {
        all: 1,
        active: 1,
        pending: 0,
        blocked: 0,
        deleted: 0,
        deactivated: 0,
      },
    } satisfies AdminUserPageDto),
  );
  await page.route(`**/Identity/admin/users/${ANNA.id}`, (route) =>
    json(route, 200, ANNA_DETAIL),
  );
  await page.route(/\/Identity\/admin\/users\/[^/]+\/audit(\?.*)?$/, (route) =>
    json(route, 200, { items: [], nextCursor: null } satisfies AuditPageDto),
  );
  await page.route(`**/Identity/admin/users/${ANNA.id}/block`, (route) =>
    json(route, 200, {
      ...ANNA_DETAIL,
      status: 'blocked',
      block: {
        blockedAt: '2026-12-06T10:00:00Z',
        until: null,
        reason: null,
        showReason: false,
        blockedBy: { id: TEST_USER.id, email: TEST_USER.email },
      },
    } satisfies AdminUserDto),
  );
  await page.route(/\/Notification\/admin\/sent(\?.*)?$/, (route) =>
    json(route, 200, { items: [], nextCursor: null } satisfies SentPageDto),
  );
}

test('a user without the role gets the same page as for a missing address', async ({
  page,
}) => {
  await mockAdmin(page, 'User');
  await page.goto('/app/admin/users');
  await expect(page).toHaveURL(/\/app\/admin\/users$/);
  await expect(
    page.getByRole('heading', { level: 1, name: 'Nie ma takiej strony' }),
  ).toBeVisible();
});

test('an unknown address inside the panel shows "Nie ma takiej strony"', async ({
  page,
}) => {
  await mockAdmin(page, 'User');
  await page.goto('/app/nie-ma');
  await expect(page).toHaveURL(/\/app\/nie-ma$/);
  await expect(
    page.getByRole('heading', { level: 1, name: 'Nie ma takiej strony' }),
  ).toBeVisible();
});

test('email delivery table keeps its height when the response is empty', async ({
  page,
}) => {
  await mockAdmin(page);
  let release: () => void = () => undefined;
  const pending = new Promise<void>((resolve) => (release = resolve));
  await page.route('**/Mailer/admin/deliveries', async (route) => {
    await pending;
    await json(route, 200, []);
  });

  try {
    await page.goto('/app/admin/email-deliveries');
    const table = page.getByRole('table', { name: 'Status wysyłek' });
    await expect(table.getByRole('status')).toBeVisible();
    await page.evaluate(() => document.fonts.ready.then(() => undefined));
    const height = await table.evaluate(
      (element) => element.getBoundingClientRect().height,
    );

    release();
    await expect(table.getByText('Brak zdarzeń dostarczenia.')).toBeVisible();
    const loadedHeight = await table.evaluate(
      (element) => element.getBoundingClientRect().height,
    );
    expect(loadedHeight).toBe(height);
  } finally {
    release();
  }
});

test(
  'an administrator opens a user from the list and blocks the account',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockAdmin(page);
    // Links of the panel show in the sidebar inside /app/admin (§ 1).
    await page.goto('/app/admin');
    await page
      .getByRole('link', { name: 'Użytkownicy' })
      .filter({ visible: true })
      .first()
      .click();
    await expect(page).toHaveURL(/\/app\/admin\/users$/);
    await expect(
      page.getByRole('link', { name: /anna@example.pl/ }),
    ).toBeVisible();

    await page.getByRole('link', { name: /anna@example.pl/ }).click();
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'anna@example.pl',
    );

    await page.getByRole('button', { name: 'Zablokuj konto' }).click();
    await page
      .getByRole('alertdialog')
      .getByRole('button', { name: 'Zablokuj' })
      .click();
    await expect(
      page.getByText('Konto zablokowane bezterminowo').first(),
    ).toBeVisible();
  },
);

test(
  'hovering "Pulpit" opens every section of the panel, admin included',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockAdmin(page);
    await page.goto('/app/dashboard');
    const nav = page.getByRole('navigation', { name: 'Główna nawigacja' });
    await nav.getByRole('link', { name: 'Pulpit' }).hover();
    const menu = page.getByRole('region', { name: 'Wszystkie sekcje panelu' });
    await expect(menu).toBeVisible();
    await expect(
      menu.getByRole('link', { name: /Zbiórka zdjęć/ }),
    ).toBeVisible();
    await expect(
      nav.getByRole('button', { name: 'Pokaż wszystkie sekcje panelu' }),
    ).toHaveAttribute('aria-expanded', 'true');

    await menu.getByRole('link', { name: /Opublikuj aktualizację/ }).click();
    await expect(page).toHaveURL(/\/app\/admin\/messages\/new\?type=update$/);
    await expect(menu).toBeHidden();
  },
);

test(
  'the "Pulpit" menu of a user has no admin section and closes with Escape',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockAdmin(page, 'User');
    await page.goto('/app/dashboard');
    const toggle = page.getByRole('button', {
      name: 'Pokaż wszystkie sekcje panelu',
    });
    await toggle.click();
    const menu = page.getByRole('region', { name: 'Wszystkie sekcje panelu' });
    await expect(
      menu.getByRole('link', { name: /Zbiórka zdjęć/ }),
    ).toBeVisible();
    await expect(menu).not.toContainText('Administracja');
    await page.keyboard.press('Escape');
    await expect(menu).toBeHidden();
    await expect(toggle).toBeFocused();
  },
);
