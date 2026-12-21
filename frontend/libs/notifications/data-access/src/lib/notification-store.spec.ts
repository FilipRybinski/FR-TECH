import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';
import * as z from 'zod/mini';

import { NotificationStore } from './notification-store';
import type { NotificationDto } from '@fr-tech/shared/util-api-contracts/notification/types';

const N1 = '0d6a0c1e-0000-4000-8000-000000000001';
const N2 = '0d6a0c1e-0000-4000-8000-000000000002';
const N3 = '0d6a0c1e-0000-4000-8000-000000000003';

const item = (
  id: string,
  type: NotificationDto['type'],
  read = false,
): NotificationDto => ({
  id,
  type,
  audience: type === 'update' ? 'public' : 'user',
  label: 'x',
  // Titles name the last digit of the id: Tytuł 1, Tytuł 2.
  title: `Tytuł ${id.slice(-1)}`,
  text: 'Treść',
  createdAt: '2026-12-05T10:00:00Z',
  read,
  link: null,
});

/** Lets TanStack Query start its fetches. */
const settle = () => new Promise((resolve) => setTimeout(resolve));

function setup(signedIn: boolean) {
  const status = signal<'authenticated' | 'anonymous'>(
    signedIn ? 'authenticated' : 'anonymous',
  );
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideTanStackQuery(
        () =>
          new QueryClient({ defaultOptions: { queries: { retry: false } } }),
      ),
      {
        provide: AuthStore,
        useValue: {
          status,
          isAuthenticated: () => status() === 'authenticated',
        },
      },
    ],
  });
  const store = TestBed.inject(NotificationStore);
  const http = TestBed.inject(HttpTestingController);
  return { store, http };
}

/** The visitor accepted functional storage in the cookie banner. */
function acceptFunctionalStorage(): void {
  localStorage.setItem(
    'cookie-consent',
    JSON.stringify({
      version: 1,
      functional: true,
      decidedAt: new Date().toISOString(),
    }),
  );
}

describe('NotificationStore (guest)', () => {
  beforeEach(() => localStorage.clear());

  async function loaded() {
    const ctx = setup(false);
    TestBed.tick();
    await settle();
    ctx.http
      .expectOne('/Notification/public')
      .flush([item(N1, 'update'), item(N2, 'admin')]);
    await settle();
    return ctx;
  }

  it('loads public notifications and counts the unread ones', async () => {
    const { store } = await loaded();
    expect(store.notifications()).toHaveLength(2);
    expect(store.unreadCount()).toBe(2);
  });

  it('keeps read and deleted state on this device, with undo', async () => {
    acceptFunctionalStorage();
    const { store } = await loaded();
    await store.markRead(N1);
    expect(store.unreadCount()).toBe(1);
    await store.remove(N2);
    expect(store.notifications().map((n) => n.id)).toEqual([N1]);
    expect(store.lastRemoved()).toEqual([N2]);
    TestBed.tick();
    expect(
      JSON.parse(localStorage.getItem('notifications.read') ?? ''),
    ).toEqual([N1]);
    expect(
      JSON.parse(localStorage.getItem('notifications.hidden') ?? ''),
    ).toEqual([N2]);

    await store.undoRemove();
    expect(store.notifications()).toHaveLength(2);
    expect(store.lastRemoved()).toBeNull();
  });

  it('deletes and marks read only the current tab', async () => {
    const { store } = await loaded();
    await store.markAllRead('updates');
    expect(store.notifications().find((n) => n.id === N2)?.read).toBe(false);
    await store.removeAll('messages');
    expect(store.notifications().map((n) => n.id)).toEqual([N1]);
  });
});

describe('NotificationStore (signed in)', () => {
  beforeEach(() => localStorage.clear());

  async function loaded() {
    const ctx = setup(true);
    TestBed.tick();
    await settle();
    ctx.http
      .expectOne((req) => req.url === '/Notification')
      .flush({
        items: [item(N1, 'admin'), item(N2, 'update')],
        nextCursor: null,
      });
    ctx.http.expectOne('/Notification/unread-count').flush({ count: 7 });
    await settle();
    return ctx;
  }

  it('shows the server counter', async () => {
    const { store } = await loaded();
    expect(store.unreadCount()).toBe(7);
  });

  it('marks read on the server and updates the counter at once', async () => {
    const { store, http } = await loaded();
    const done = store.markRead(N1);
    expect(store.unreadCount()).toBe(6);
    const req = http.expectOne(`/Notification/${N1}/read`);
    expect(req.request.method).toBe('POST');
    req.flush(null, { status: 204, statusText: 'No Content' });
    await done;
  });

  it('rolls back when the server fails', async () => {
    const { store, http } = await loaded();
    const done = store.remove(N1);
    expect(store.notifications()).toHaveLength(1);
    http
      .expectOne(`/Notification/${N1}`)
      .flush(null, { status: 500, statusText: 'Error' });
    await expect(done).rejects.toMatchObject({ status: 500 });
    expect(store.notifications()).toHaveLength(2);
    expect(store.unreadCount()).toBe(7);
    expect(store.lastRemoved()).toBeNull();
  });

  it('deletes all of a tab and restores them with undo', async () => {
    const { store, http } = await loaded();
    const done = store.removeAll('messages');
    const req = http.expectOne(
      (r) => r.url === '/Notification' && r.method === 'DELETE',
    );
    expect(req.request.params.get('filter')).toBe('messages');
    req.flush({ deletedIds: [N1] });
    await done;
    expect(store.lastRemoved()).toEqual([N1]);

    const undo = store.undoRemove();
    const restore = http.expectOne(`/Notification/${N1}/restore`);
    expect(restore.request.method).toBe('POST');
    restore.flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    // Refetch after the restore.
    http
      .match(() => true)
      .forEach((r) =>
        r.flush(
          r.request.url.endsWith('unread-count')
            ? { count: 7 }
            : { items: [], nextCursor: null },
        ),
      );
    await undo;
  });

  it('keeps the undo action until the server confirms, and for another try after an error', async () => {
    const { store, http } = await loaded();
    const done = store.removeAll('messages');
    http
      .expectOne((r) => r.url === '/Notification' && r.method === 'DELETE')
      .flush({ deletedIds: [N1] });
    await done;

    const failed = store.undoRemove();
    expect(store.undoing()).toBe(true);
    // The action is still there while the request runs.
    expect(store.lastRemoved()).toEqual([N1]);
    // A second call during the request sends nothing.
    await store.undoRemove();
    http
      .expectOne(`/Notification/${N1}/restore`)
      .flush(null, { status: 500, statusText: 'Error' });
    await settle();
    // The lists are fetched again even after a failure.
    http
      .match(() => true)
      .forEach((r) =>
        r.flush(
          r.request.url.endsWith('unread-count')
            ? { count: 7 }
            : { items: [], nextCursor: null },
        ),
      );
    await expect(failed).rejects.toMatchObject({ status: 500 });
    expect(store.undoing()).toBe(false);
    expect(store.lastRemoved()).toEqual([N1]);

    const again = store.undoRemove();
    http
      .expectOne(`/Notification/${N1}/restore`)
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    http
      .match(() => true)
      .forEach((r) =>
        r.flush(
          r.request.url.endsWith('unread-count')
            ? { count: 7 }
            : { items: [], nextCursor: null },
        ),
      );
    await again;
    expect(store.lastRemoved()).toBeNull();
  });

  it('restores more than 500 ids in requests of at most 500', async () => {
    const { store, http } = await loaded();
    const ids = Array.from(
      { length: 1_201 },
      (_, n) => `0d6a0c1e-0000-4000-8000-${String(n).padStart(12, '0')}`,
    );
    const done = store.removeAll('messages');
    http
      .expectOne((r) => r.url === '/Notification' && r.method === 'DELETE')
      .flush({ deletedIds: ids });
    await done;

    const undo = store.undoRemove();
    const sizes: number[] = [];
    for (let i = 0; i < 3; i++) {
      await settle();
      const req = http.expectOne('/Notification/restore');
      sizes.push(
        z.object({ ids: z.array(z.string()) }).parse(req.request.body).ids
          .length,
      );
      req.flush(null, { status: 204, statusText: 'No Content' });
    }
    expect(sizes).toEqual([500, 500, 201]);
    await settle();
    http
      .match(() => true)
      .forEach((r) =>
        r.flush(
          r.request.url.endsWith('unread-count')
            ? { count: 7 }
            : { items: [], nextCursor: null },
        ),
      );
    await undo;
  });
});

describe('NotificationStore (older pages)', () => {
  beforeEach(() => localStorage.clear());

  it('appends the next page until the last one', async () => {
    const { store, http } = setup(true);
    TestBed.tick();
    await settle();
    http
      .expectOne((req) => req.url === '/Notification')
      .flush({ items: [item(N1, 'admin')], nextCursor: 'c1' });
    http.expectOne('/Notification/unread-count').flush({ count: 1 });
    await settle();
    expect(store.hasMore()).toBe(true);

    const more = store.loadMore();
    const page = http.expectOne(
      (req) => req.url === '/Notification' && req.params.get('cursor') === 'c1',
    );
    page.flush({
      items: [item(N1, 'admin'), item(N2, 'update')],
      nextCursor: null,
    });
    await more;
    await settle();
    expect(store.notifications().map((n) => n.id)).toEqual([N1, N2]);
    expect(store.hasMore()).toBe(false);
  });
});

describe('NotificationStore (live updates)', () => {
  beforeEach(() => localStorage.clear());

  async function signedIn() {
    const ctx = setup(true);
    TestBed.tick();
    await settle();
    ctx.http
      .expectOne((req) => req.url === '/Notification')
      .flush({
        items: [item(N1, 'admin'), item(N2, 'update')],
        nextCursor: null,
      });
    ctx.http.expectOne('/Notification/unread-count').flush({ count: 2 });
    await settle();
    return ctx;
  }

  it('puts a new notification on top and counts it once', async () => {
    const { store } = await signedIn();
    store.applyCreated(item(N3, 'admin'));
    store.applyCreated(item(N3, 'admin'));
    expect(store.notifications().map((n) => n.id)).toEqual([N3, N1, N2]);
    expect(store.unreadCount()).toBe(3);
  });

  it('repeats a change made on another tab with the server counter', async () => {
    const { store } = await signedIn();
    store.applyStateChange({ action: 'read', ids: [N1], unreadCount: 1 });
    expect(store.notifications().find((n) => n.id === N1)?.read).toBe(true);
    expect(store.unreadCount()).toBe(1);
    store.applyStateChange({ action: 'deleted', ids: [N2], unreadCount: 0 });
    expect(store.notifications().map((n) => n.id)).toEqual([N1]);
    expect(store.unreadCount()).toBe(0);
  });

  it('removes a withdrawn announcement and its unread mark', async () => {
    const { store } = await signedIn();
    store.applyWithdrawn(N2);
    expect(store.notifications().map((n) => n.id)).toEqual([N1]);
    expect(store.unreadCount()).toBe(1);
    store.applyWithdrawn('unknown');
    expect(store.unreadCount()).toBe(1);
  });

  it('removes a withdrawn announcement for a guest', async () => {
    const ctx = setup(false);
    TestBed.tick();
    await settle();
    ctx.http
      .expectOne('/Notification/public')
      .flush([item(N1, 'update'), item(N2, 'admin')]);
    await settle();
    ctx.store.applyWithdrawn(N1);
    expect(ctx.store.notifications().map((n) => n.id)).toEqual([N2]);
    expect(ctx.store.unreadCount()).toBe(1);
  });
});
