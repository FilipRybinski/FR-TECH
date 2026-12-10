import { provideRouter } from '@angular/router';
import { AdminApi } from '@myapp/admin/data-access';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import adminPl from '../i18n/pl.json';
import { AdminConfirm } from './shared/confirm';
import type { AdminUserListItemDto } from '@myapp/shared/util-api-contracts/identity/types';
import type { SentItemDto } from '@myapp/shared/util-api-contracts/notification/types';

export function listItem(
  overrides: Partial<AdminUserListItemDto> = {},
): AdminUserListItemDto {
  return {
    id: 'u1',
    email: 'anna@example.com',
    name: 'Anna',
    surname: 'Nowak',
    initials: 'AN',
    role: 'User',
    status: 'active',
    deniedModules: [],
    createdAt: '2026-12-01T10:00:00Z',
    lastSeenAt: null,
    deletedAt: null,
    purgeAt: null,
    deletedBySelf: false,
    twoFactorEnabled: false,
    ...overrides,
  };
}

export function sentItem(overrides: Partial<SentItemDto> = {}): SentItemDto {
  return {
    id: 'n1',
    kind: 'update',
    title: 'Wersja 2.0',
    createdAt: '2026-12-06T10:00:00Z',
    createdBy: { id: 'a1', name: 'Admin Test' },
    audience: 'everyone',
    recipients: null,
    expiresAt: null,
    withdrawn: false,
    status: 'active',
    ...overrides,
  };
}

/** Fake API: every method is a vi.fn the test configures. */
export function fakeApi() {
  return {
    listUsers: vi.fn(),
    exportUsers: vi.fn(),
    getUser: vi.fn(),
    audit: vi.fn(),
    confirmEmail: vi.fn(async () => undefined),
    resendConfirmation: vi.fn(async () => undefined),
    changeRole: vi.fn(),
    setModules: vi.fn(),
    block: vi.fn(),
    unblock: vi.fn(),
    deleteUser: vi.fn(async () => undefined),
    restore: vi.fn(),
    bulk: vi.fn(),
    sent: vi.fn(),
    emailDeliveries: vi.fn(),
    createAnnouncement: vi.fn(async () => undefined),
    sendDirectBatch: vi.fn(),
    withdraw: vi.fn(async () => undefined),
  };
}

export function adminProviders(
  api: ReturnType<typeof fakeApi>,
  confirmed = true,
) {
  return [
    provideRouter([]),
    provideI18nTesting({ admin: adminPl }),
    provideTanStackQuery(
      () => new QueryClient({ defaultOptions: { queries: { retry: false } } }),
    ),
    { provide: AdminApi, useValue: api },
    { provide: AdminConfirm, useValue: { ask: vi.fn(async () => confirmed) } },
  ];
}

/** Lets queries settle and the view update. */
export async function settle(fixture: {
  whenStable(): Promise<unknown>;
}): Promise<void> {
  for (let i = 0; i < 3; i++) {
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();
  }
}

export function buttonByText(
  root: HTMLElement,
  text: string,
): HTMLButtonElement {
  const button = [...root.querySelectorAll('button')].find(
    (b) => b.textContent?.trim() === text,
  );
  if (!button) throw new Error(`no button "${text}"`);
  return button;
}
