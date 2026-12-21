import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { NotificationStore } from '@fr-tech/notifications/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import { NotificationBell } from './notification-bell';
import type { NotificationDto } from '@fr-tech/shared/util-api-contracts/notification/types';

const N1 = '0d6a0c1e-0000-4000-8000-000000000001';
const N2 = '0d6a0c1e-0000-4000-8000-000000000002';

const item = (
  id: string,
  type: NotificationDto['type'],
  read = false,
): NotificationDto => ({
  id,
  type,
  audience: 'public',
  label: 'x',
  // Titles name the last digit of the id: Tytuł 1, Tytuł 2.
  title: `Tytuł ${id.slice(-1)}`,
  text: 'Treść',
  createdAt: new Date().toISOString(),
  read,
  link: null,
});

function fakeStore(guest: boolean) {
  const notifications = signal<NotificationDto[]>([
    item(N1, 'update'),
    item(N2, 'admin', true),
  ]);
  const lastRemoved = signal<string[] | null>(null);
  return {
    notifications,
    lastRemoved,
    undoing: signal(false),
    isGuest: signal(guest),
    isLoading: signal(false),
    hasMore: signal(!guest),
    loadingMore: signal(false),
    loadMore: vi.fn(async () => undefined),
    unreadCount: () => notifications().filter((n) => !n.read).length,
    refresh: vi.fn(),
    markRead: vi.fn(async () => undefined),
    markAllRead: vi.fn(async () => undefined),
    remove: vi.fn(async (id: string) => {
      notifications.update((list) => list.filter((n) => n.id !== id));
      lastRemoved.set([id]);
    }),
    removeAll: vi.fn(async () => {
      lastRemoved.set(notifications().map((n) => n.id));
      notifications.set([]);
    }),
    undoRemove: vi.fn(async () => lastRemoved.set(null)),
    clearUndo: vi.fn(() => lastRemoved.set(null)),
  };
}

async function setup(guest = true) {
  const store = fakeStore(guest);
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideI18nTesting(),
      { provide: NotificationStore, useValue: store },
    ],
  });
  const fixture = TestBed.createComponent(NotificationBell);
  await fixture.whenStable();
  const el: HTMLElement = fixture.nativeElement;
  const bell = () =>
    el.querySelector<HTMLButtonElement>('button[aria-haspopup]');
  const button = (text: string) =>
    [...el.querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => b.textContent?.trim() === text,
    );
  const openPanel = async () => {
    bell()?.click();
    await fixture.whenStable();
  };
  return { fixture, el, store, bell, button, openPanel };
}

describe('NotificationBell', () => {
  it('shows the unread counter in the label', async () => {
    const { bell } = await setup();
    expect(bell()?.getAttribute('aria-label')).toBe('Powiadomienia, nowe: 1');
    expect(bell()?.getAttribute('aria-expanded')).toBe('false');
  });

  it('opens the panel, refreshes and lists notifications', async () => {
    const { el, bell, store, openPanel } = await setup();
    await openPanel();
    expect(bell()?.getAttribute('aria-expanded')).toBe('true');
    expect(store.refresh).toHaveBeenCalled();
    const dialog = el.querySelector('[role="dialog"]');
    expect(dialog?.textContent).toContain('Tytuł 1');
    expect(dialog?.textContent).toContain('Aktualizacja');
    expect(dialog?.textContent).toContain('Administrator');
    expect(dialog?.textContent).toContain('Zaloguj się');
  });

  it('shows a skeleton instead of the list while it loads', async () => {
    const { el, fixture, store, openPanel } = await setup();
    store.isLoading.set(true);
    await openPanel();
    const skeleton = el.querySelector('app-skeleton-list');
    expect(skeleton?.getAttribute('role')).toBe('status');
    expect(skeleton?.textContent).toContain('Wczytywanie…');
    expect(el.textContent).not.toContain('Tytuł 1');

    store.isLoading.set(false);
    await fixture.whenStable();
    expect(el.querySelector('app-skeleton-list')).toBeNull();
    expect(el.textContent).toContain('Tytuł 1');
  });

  it('filters by tab', async () => {
    const { el, fixture, openPanel } = await setup();
    await openPanel();
    el.querySelector<HTMLButtonElement>('[data-filter="messages"]')?.click();
    await fixture.whenStable();
    expect(el.textContent).not.toContain('Tytuł 1');
    expect(el.textContent).toContain('Tytuł 2');
  });

  it('marks a clicked notification as read', async () => {
    const { el, store, openPanel } = await setup();
    await openPanel();
    [...el.querySelectorAll<HTMLButtonElement>('[role="dialog"] button')]
      .find((b) => b.textContent?.includes('Tytuł 1'))
      ?.click();
    expect(store.markRead).toHaveBeenCalledWith(N1);
  });

  it('deletes one with undo', async () => {
    const { el, fixture, store, button, openPanel } = await setup();
    await openPanel();
    el.querySelector<HTMLButtonElement>(
      '[aria-label="Usuń: Tytuł 1"]',
    )?.click();
    await fixture.whenStable();
    expect(store.remove).toHaveBeenCalledWith(N1);
    expect(el.textContent).toContain('Usunięto 1 powiadomienie.');
    button('Cofnij')?.click();
    expect(store.undoRemove).toHaveBeenCalled();
  });

  it('asks before deleting all', async () => {
    const { el, fixture, store, button, openPanel } = await setup(false);
    await openPanel();
    button('Usuń wszystkie')?.click();
    await fixture.whenStable();
    expect(el.textContent).toContain(
      'Usunąć do 500 najnowszych powiadomień z tej zakładki?',
    );
    expect(store.removeAll).not.toHaveBeenCalled();
    button('Usuń')?.click();
    await fixture.whenStable();
    expect(store.removeAll).toHaveBeenCalledWith('all');
    expect(el.textContent).toContain('Usunięto 2 powiadomienia.');
    expect(el.textContent).toContain('Nie masz żadnych powiadomień.');
    button('Pokaż starsze')?.click();
    expect(store.loadMore).toHaveBeenCalled();
  });

  it('closes on Escape and on a click outside', async () => {
    const { fixture, bell, openPanel } = await setup();
    await openPanel();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await fixture.whenStable();
    expect(bell()?.getAttribute('aria-expanded')).toBe('false');

    await openPanel();
    document.body.click();
    await fixture.whenStable();
    expect(bell()?.getAttribute('aria-expanded')).toBe('false');
  });

  describe('link to the inbox', () => {
    const link = (el: HTMLElement) =>
      [...el.querySelectorAll<HTMLAnchorElement>('a')].find(
        (a) => a.textContent?.trim() === 'Zobacz wszystkie komunikaty',
      );

    it('leads a signed-in user to /app/notifications, next to "Pokaż starsze"', async () => {
      const { el, button, openPanel } = await setup(false);
      await openPanel();
      expect(link(el)?.getAttribute('href')).toBe('/app/notifications');
      expect(button('Pokaż starsze')).toBeDefined();
    });

    it('is not shown to a guest', async () => {
      const { el, openPanel } = await setup(true);
      await openPanel();
      expect(el.querySelector('[role="dialog"]')).not.toBeNull();
      expect(link(el)).toBeUndefined();
    });

    it('closes the panel when clicked', async () => {
      const { el, fixture, bell, openPanel } = await setup(false);
      await openPanel();
      const navigate = vi
        .spyOn(TestBed.inject(Router), 'navigateByUrl')
        .mockResolvedValue(true);
      link(el)?.click();
      await fixture.whenStable();
      expect(navigate).toHaveBeenCalled();
      expect(bell()?.getAttribute('aria-expanded')).toBe('false');
    });
  });
});
