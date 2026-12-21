import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import type { NotificationDto } from '@fr-tech/shared/util-api-contracts/notification/types';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import { type InboxData, inboxItems, inboxQueryKeys } from './inbox-queries';
import { NotificationApi } from './notification-api';
import { NotificationStore } from './notification-store';

const N1 = '0d6a0c1e-0000-4000-8000-000000000001';
const N2 = '0d6a0c1e-0000-4000-8000-000000000002';
const OLD = '0d6a0c1e-0000-4000-8000-000000000009';
const OLD_READ = '0d6a0c1e-0000-4000-8000-000000000008';

const item = (id: string, read = false): NotificationDto => ({
  id,
  type: 'admin',
  audience: 'user',
  label: 'Administrator',
  title: `Tytuł ${id.slice(-1)}`,
  text: 'Treść',
  createdAt: '2026-12-05T10:00:00Z',
  read,
  link: null,
});

const page = (items: NotificationDto[]): InboxData => ({
  pages: [{ items, nextCursor: null }],
  pageParams: [null],
});

const settle = () => new Promise((resolve) => setTimeout(resolve));

const NO_CONTENT = { status: 204, statusText: 'No Content' };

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
  return {
    store: TestBed.inject(NotificationStore),
    http: TestBed.inject(HttpTestingController),
    queryClient: TestBed.inject(QueryClient),
  };
}

describe('NotificationApi.listInbox', () => {
  beforeEach(() => {
    setup(false);
  });

  it('asks for a page of the chosen status (no cursor on the first page)', async () => {
    const http = TestBed.inject(HttpTestingController);
    const done = TestBed.inject(NotificationApi).listInbox('unread');
    const req = http.expectOne((r) => r.url === '/Notification/inbox');
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('status')).toBe('unread');
    expect(req.request.params.get('limit')).toBe('20');
    expect(req.request.params.has('cursor')).toBe(false);
    req.flush({ items: [item(N1)], nextCursor: 'next' });
    await expect(done).resolves.toEqual({
      items: [item(N1)],
      nextCursor: 'next',
    });
  });

  it('sends the cursor of the next page', async () => {
    const http = TestBed.inject(HttpTestingController);
    const done = TestBed.inject(NotificationApi).listInbox('all', 'abc');
    const req = http.expectOne((r) => r.url === '/Notification/inbox');
    expect(req.request.params.get('status')).toBe('all');
    expect(req.request.params.get('cursor')).toBe('abc');
    req.flush({ items: [], nextCursor: null });
    await done;
  });

  it('rejects a body that does not match the contract', async () => {
    const http = TestBed.inject(HttpTestingController);
    const done = TestBed.inject(NotificationApi).listInbox('all');
    http
      .expectOne((r) => r.url === '/Notification/inbox')
      .flush({ items: [{ id: 1 }], nextCursor: null });
    await expect(done).rejects.toThrow();
  });
});

describe('NotificationStore.markReadById', () => {
  beforeEach(() => localStorage.clear());

  /** The bell holds N1 and N2; the inbox also has older messages the bell never loaded. */
  async function loaded() {
    const ctx = setup(true);
    TestBed.tick();
    await settle();
    ctx.http
      .expectOne((req) => req.url === '/Notification')
      .flush({ items: [item(N1), item(N2, true)], nextCursor: null });
    ctx.http.expectOne('/Notification/unread-count').flush({ count: 7 });
    await settle();
    ctx.queryClient.setQueryData(
      inboxQueryKeys.status('all'),
      page([item(N1), item(OLD), item(OLD_READ, true)]),
    );
    ctx.queryClient.setQueryData(
      inboxQueryKeys.status('unread'),
      page([item(N1), item(OLD)]),
    );
    return ctx;
  }

  const ids = (ctx: { queryClient: QueryClient }, status: 'all' | 'unread') =>
    inboxItems(
      ctx.queryClient.getQueryData<InboxData>(inboxQueryKeys.status(status)),
    );

  it('calls the API and lowers the counter for a message the bell never loaded', async () => {
    const ctx = await loaded();
    const done = ctx.store.markReadById(OLD);
    expect(ctx.store.unreadCount()).toBe(6);
    const req = ctx.http.expectOne(`/Notification/${OLD}/read`);
    expect(req.request.method).toBe('POST');
    req.flush(null, NO_CONTENT);
    await done;
    expect(ctx.store.unreadCount()).toBe(6);
    // Still unread in the bell's list: the bell's data was not touched.
    expect(ctx.store.notifications().map((n) => n.read)).toEqual([false, true]);
  });

  it('marks it read in "all" and drops it from "unread"', async () => {
    const ctx = await loaded();
    const done = ctx.store.markReadById(OLD);
    ctx.http.expectOne(`/Notification/${OLD}/read`).flush(null, NO_CONTENT);
    await done;
    expect(ids(ctx, 'all').find((n) => n.id === OLD)?.read).toBe(true);
    expect(ids(ctx, 'unread').map((n) => n.id)).toEqual([N1]);
  });

  it('marks a message that is also in the bell read there and counts it once', async () => {
    const ctx = await loaded();
    const done = ctx.store.markReadById(N1);
    expect(ctx.store.unreadCount()).toBe(6);
    expect(ctx.store.notifications()[0].read).toBe(true);
    ctx.http.expectOne(`/Notification/${N1}/read`).flush(null, NO_CONTENT);
    await done;
    expect(ctx.store.unreadCount()).toBe(6);
  });

  it('keeps the counter for a message that was already read', async () => {
    const ctx = await loaded();
    const done = ctx.store.markReadById(OLD_READ);
    expect(ctx.store.unreadCount()).toBe(7);
    ctx.http
      .expectOne(`/Notification/${OLD_READ}/read`)
      .flush(null, NO_CONTENT);
    await done;
    expect(ctx.store.unreadCount()).toBe(7);
  });

  it('rolls everything back when the server fails', async () => {
    const ctx = await loaded();
    const done = ctx.store.markReadById(N1);
    expect(ctx.store.unreadCount()).toBe(6);
    ctx.http
      .expectOne(`/Notification/${N1}/read`)
      .flush(null, { status: 500, statusText: 'Error' });
    await expect(done).rejects.toMatchObject({ status: 500 });
    expect(ctx.store.unreadCount()).toBe(7);
    expect(ctx.store.notifications()[0].read).toBe(false);
    expect(ids(ctx, 'all').find((n) => n.id === N1)?.read).toBe(false);
    expect(ids(ctx, 'unread').map((n) => n.id)).toEqual([N1, OLD]);
  });

  it('does nothing for a guest', () => {
    const ctx = setup(false);
    return ctx.store.markReadById(OLD).then(() => ctx.http.verify());
  });
});

describe('NotificationStore.removeById', () => {
  beforeEach(() => localStorage.clear());

  /** Same data as for `markReadById`: the bell holds N1 and N2, the inbox also older messages. */
  async function loaded() {
    const ctx = setup(true);
    TestBed.tick();
    await settle();
    ctx.http
      .expectOne((req) => req.url === '/Notification')
      .flush({ items: [item(N1), item(N2, true)], nextCursor: null });
    ctx.http.expectOne('/Notification/unread-count').flush({ count: 7 });
    await settle();
    ctx.queryClient.setQueryData(
      inboxQueryKeys.status('all'),
      page([item(N1), item(OLD), item(OLD_READ, true)]),
    );
    ctx.queryClient.setQueryData(
      inboxQueryKeys.status('unread'),
      page([item(N1), item(OLD)]),
    );
    return ctx;
  }

  const ids = (ctx: { queryClient: QueryClient }, status: 'all' | 'unread') =>
    inboxItems(
      ctx.queryClient.getQueryData<InboxData>(inboxQueryKeys.status(status)),
    ).map((n) => n.id);

  it('hides an unread message at once everywhere and lowers the counter by one', async () => {
    const ctx = await loaded();
    const done = ctx.store.removeById(N1);
    expect(ctx.store.unreadCount()).toBe(6);
    expect(ctx.store.notifications().map((n) => n.id)).toEqual([N2]);
    expect(ids(ctx, 'all')).toEqual([OLD, OLD_READ]);
    expect(ids(ctx, 'unread')).toEqual([OLD]);
    const req = ctx.http.expectOne(`/Notification/${N1}`);
    expect(req.request.method).toBe('DELETE');
    req.flush(null, NO_CONTENT);
    await done;
    expect(ctx.store.lastRemoved()).toEqual([N1]);
    expect(ctx.store.unreadCount()).toBe(6);
  });

  it('keeps the counter for a read message and works for one the bell never loaded', async () => {
    const ctx = await loaded();
    const done = ctx.store.removeById(OLD_READ);
    expect(ctx.store.unreadCount()).toBe(7);
    expect(ids(ctx, 'all')).toEqual([N1, OLD]);
    ctx.http.expectOne(`/Notification/${OLD_READ}`).flush(null, NO_CONTENT);
    await done;
    expect(ctx.store.lastRemoved()).toEqual([OLD_READ]);
  });

  it('rolls everything back and offers no undo when the server fails', async () => {
    const ctx = await loaded();
    const done = ctx.store.removeById(N1);
    ctx.http
      .expectOne(`/Notification/${N1}`)
      .flush(null, { status: 500, statusText: 'Error' });
    await expect(done).rejects.toMatchObject({ status: 500 });
    expect(ctx.store.unreadCount()).toBe(7);
    expect(ctx.store.notifications().map((n) => n.id)).toEqual([N1, N2]);
    expect(ids(ctx, 'all')).toEqual([N1, OLD, OLD_READ]);
    expect(ids(ctx, 'unread')).toEqual([N1, OLD]);
    expect(ctx.store.lastRemoved()).toBeNull();
  });

  it('undo of one message uses the single endpoint and fetches the lists again', async () => {
    const ctx = await loaded();
    const done = ctx.store.removeById(N1);
    ctx.http.expectOne(`/Notification/${N1}`).flush(null, NO_CONTENT);
    await done;

    const undo = ctx.store.undoRemove();
    const req = ctx.http.expectOne(`/Notification/${N1}/restore`);
    expect(req.request.method).toBe('POST');
    req.flush(null, NO_CONTENT);
    await settle();
    expect(ctx.store.lastRemoved()).toBeNull();
    ctx.http
      .match(() => true)
      .forEach((r) =>
        r.flush(
          r.request.url.endsWith('unread-count')
            ? { count: 7 }
            : { items: [item(N1), item(N2, true)], nextCursor: null },
        ),
      );
    await undo;
  });

  it('does nothing for a guest', () => {
    const ctx = setup(false);
    return ctx.store.removeById(OLD).then(() => ctx.http.verify());
  });
});

describe('NotificationStore live updates reach the inbox', () => {
  beforeEach(() => localStorage.clear());

  async function loaded() {
    const ctx = setup(true);
    TestBed.tick();
    await settle();
    ctx.http
      .expectOne((req) => req.url === '/Notification')
      .flush({ items: [item(N1)], nextCursor: null });
    ctx.http.expectOne('/Notification/unread-count').flush({ count: 2 });
    await settle();
    ctx.queryClient.setQueryData(
      inboxQueryKeys.status('all'),
      page([item(N1), item(OLD)]),
    );
    ctx.queryClient.setQueryData(
      inboxQueryKeys.status('unread'),
      page([item(N1), item(OLD)]),
    );
    return ctx;
  }

  const read = (ctx: { queryClient: QueryClient }, status: 'all' | 'unread') =>
    inboxItems(
      ctx.queryClient.getQueryData<InboxData>(inboxQueryKeys.status(status)),
    ).map((n) => [n.id, n.read]);

  it('read on another tab', async () => {
    const ctx = await loaded();
    ctx.store.applyStateChange({
      action: 'read',
      ids: [OLD],
      unreadCount: 1,
    });
    expect(read(ctx, 'all')).toEqual([
      [N1, false],
      [OLD, true],
    ]);
    expect(read(ctx, 'unread')).toEqual([[N1, false]]);
    expect(ctx.store.unreadCount()).toBe(1);
  });

  it('deleted on another tab', async () => {
    const ctx = await loaded();
    ctx.store.applyStateChange({
      action: 'deleted',
      ids: [N1],
      unreadCount: 1,
    });
    expect(read(ctx, 'all')).toEqual([[OLD, false]]);
    expect(read(ctx, 'unread')).toEqual([[OLD, false]]);
  });

  it('withdrawn announcement', async () => {
    const ctx = await loaded();
    ctx.store.applyWithdrawn(OLD);
    expect(read(ctx, 'all')).toEqual([[N1, false]]);
    expect(read(ctx, 'unread')).toEqual([[N1, false]]);
  });

  it('restored: the inbox is fetched again', async () => {
    const ctx = await loaded();
    const spy = vi.spyOn(ctx.queryClient, 'invalidateQueries');
    ctx.store.applyStateChange({
      action: 'restored',
      ids: [N1],
      unreadCount: 2,
    });
    expect(spy).toHaveBeenCalledWith({ queryKey: inboxQueryKeys.all() });
  });
});
