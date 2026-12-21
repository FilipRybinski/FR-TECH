import { computed, effect, inject, signal } from '@angular/core';
import {
  patchState,
  signalStore,
  withComputed,
  withHooks,
  withMethods,
  withProps,
  withState,
} from '@ngrx/signals';
import { AuthStore } from '@fr-tech/auth/data-access';
import { injectQuery, QueryClient } from '@tanstack/angular-query';

import { readGuestState, storeGuestState } from './guest-storage';
import {
  inboxItems,
  inboxQueryKeys,
  mapInbox,
  type InboxData,
} from './inbox-queries';
import { matchesFilter, type NotificationFilter } from './models';
import { NotificationApi } from './notification-api';
import type {
  NotificationDto,
  NotificationStateChangedDto,
} from '@fr-tech/shared/util-api-contracts/notification/types';

/** Who the list is for: guests see public notifications only. */
type Audience = 'guest' | 'user';

const AUDIENCES: readonly Audience[] = ['guest', 'user'];

type ListKey = readonly ['notifications', 'list', Audience];
type CountKey = readonly ['notifications', 'unread-count'];

/** Cache keys of notification data (TanStack Query). */
const notificationQueryKeys: Readonly<{
  all: () => readonly ['notifications'];
  list: (audience: Audience) => ListKey;
  unreadCount: () => CountKey;
}> = {
  all: () => ['notifications'],
  list: (audience) => ['notifications', 'list', audience],
  unreadCount: () => ['notifications', 'unread-count'],
};

interface NotificationState {
  /** Guest only: read public notifications (localStorage). */
  readIds: readonly string[];
  /** Guest only: locally hidden ("deleted") public notifications. */
  hiddenIds: readonly string[];
  /** Ids of the last deletion, for "Cofnij"; null when there is nothing to undo. */
  lastRemoved: readonly string[] | null;
  /** "Cofnij" was pressed and the server has not answered yet. */
  undoing: boolean;
}

const unique = (ids: readonly string[]) => [...new Set(ids)];

/**
 * The notification bell (SPEC § 4.6). Server data in TanStack Query (the list
 * and, for a signed-in user, the unread counter); guests keep read/deleted
 * state in localStorage. Actions update the cache at once (optimistic) and
 * roll back when the request fails; the failure itself is shown by the
 * global error snackbar.
 */
export const NotificationStore = signalStore(
  { providedIn: 'root' },
  withState<NotificationState>(() => ({
    ...readGuestState(),
    lastRemoved: null,
    undoing: false,
  })),
  withProps(() => {
    const api = inject(NotificationApi);
    const auth = inject(AuthStore);
    const audience = computed<Audience | null>(() => {
      if (auth.status() === 'unknown') return null;
      return auth.isAuthenticated() ? 'user' : 'guest';
    });
    /** Cursor of the next page of the user's list; null when everything is loaded. */
    const nextCursor = signal<string | null>(null);
    const firstPage = async (): Promise<NotificationDto[]> => {
      const page = await api.list();
      nextCursor.set(page.nextCursor ?? null);
      return page.items;
    };
    return {
      _api: api,
      _queryClient: inject(QueryClient),
      _audience: audience,
      _nextCursor: nextCursor,
      _loadingMore: signal<boolean>(false),
      _list: injectQuery(() => {
        const current = audience();
        return {
          queryKey: notificationQueryKeys.list(current ?? 'guest'),
          queryFn: () => (current === 'user' ? firstPage() : api.listPublic()),
          enabled: current !== null,
        };
      }),
      _count: injectQuery(() => ({
        queryKey: notificationQueryKeys.unreadCount(),
        queryFn: () => api.unreadCount(),
        enabled: audience() === 'user',
      })),
    };
  }),
  withComputed(
    ({
      _audience,
      _list,
      _count,
      _nextCursor,
      _loadingMore,
      readIds,
      hiddenIds,
    }) => {
      const isGuest = computed(() => _audience() !== 'user');
      const notifications = computed<readonly NotificationDto[]>(() => {
        const items = _list.data() ?? [];
        if (!isGuest()) return items;
        const hidden = new Set(hiddenIds());
        const read = new Set(readIds());
        return items
          .filter((item) => !hidden.has(item.id))
          .map((item) => (read.has(item.id) ? { ...item, read: true } : item));
      });
      const unreadInList = computed(
        () => notifications().filter((item) => !item.read).length,
      );
      return {
        isGuest,
        notifications,
        isLoading: computed(() => _list.isPending() && _audience() !== null),
        /** Older notifications of the user are on the server ("Pokaż starsze"). */
        hasMore: computed(() => !isGuest() && _nextCursor() !== null),
        loadingMore: _loadingMore.asReadonly(),
        /** Badge of the bell: the server counter for a user, the list for a guest. */
        unreadCount: computed(() =>
          isGuest() ? unreadInList() : (_count.data() ?? unreadInList()),
        ),
      };
    },
  ),
  withMethods((store) => {
    const { _api, _queryClient } = store;
    const listKey = () => notificationQueryKeys.list('user');
    const countKey = notificationQueryKeys.unreadCount();

    /** Optimistic change of the user's list and counter, rolled back on failure. */
    async function optimistic(
      change: (items: NotificationDto[]) => NotificationDto[],
      request: () => Promise<void>,
    ): Promise<void> {
      const previousList =
        _queryClient.getQueryData<NotificationDto[]>(listKey());
      const previousCount = _queryClient.getQueryData<number>(countKey);
      const before = previousList ?? [];
      const after = change(before);
      const unreadBefore = before.filter((item) => !item.read).length;
      const unreadAfter = after.filter((item) => !item.read).length;
      _queryClient.setQueryData(listKey(), after);
      if (previousCount !== undefined) {
        _queryClient.setQueryData(
          countKey,
          Math.max(0, previousCount - (unreadBefore - unreadAfter)),
        );
      }
      try {
        await request();
      } catch (error) {
        _queryClient.setQueryData(listKey(), previousList);
        _queryClient.setQueryData(countKey, previousCount);
        throw error;
      }
    }

    const markItemsRead =
      (ids: ReadonlySet<string>) => (items: NotificationDto[]) =>
        items.map((item) =>
          ids.has(item.id) ? { ...item, read: true } : item,
        );

    type InboxSnapshot = ReturnType<typeof snapshotInbox>;
    const snapshotInbox = () =>
      _queryClient.getQueriesData<InboxData>({
        queryKey: inboxQueryKeys.all(),
      });
    const restoreInbox = (snapshot: InboxSnapshot) => {
      for (const [key, data] of snapshot) _queryClient.setQueryData(key, data);
    };

    /**
     * Applies `change` to every loaded inbox view (all / unread). The unread
     * view never keeps a read item, so a read one drops out of it at once.
     */
    const patchInbox = (
      change: (items: NotificationDto[]) => NotificationDto[],
    ) => {
      for (const [key, data] of snapshotInbox()) {
        if (!data) continue;
        const status = key[2];
        _queryClient.setQueryData<InboxData>(
          key,
          mapInbox(data, (items) => {
            const changed = change(items);
            return status === 'unread'
              ? changed.filter((item) => !item.read)
              : changed;
          }),
        );
      }
    };

    const idsOf = (filter: NotificationFilter) =>
      store
        .notifications()
        .filter((item) => matchesFilter(item, filter))
        .map((item) => item.id);

    return {
      /**
       * "Pokaż starsze": appends the next page of the user's list (the full
       * history is the inbox view, decision D7). Failures stay silent: the
       * button stays and can be clicked again.
       */
      async loadMore(): Promise<void> {
        const cursor = store._nextCursor();
        if (!cursor || store._loadingMore()) return;
        store._loadingMore.set(true);
        try {
          const page = await _api.list(cursor);
          _queryClient.setQueryData<NotificationDto[]>(listKey(), (items) => {
            const known = new Set((items ?? []).map((item) => item.id));
            return [
              ...(items ?? []),
              ...page.items.filter((item) => !known.has(item.id)),
            ];
          });
          store._nextCursor.set(page.nextCursor ?? null);
        } catch {
          // Background request (no snackbar); the button stays.
        } finally {
          store._loadingMore.set(false);
        }
      },

      /** Fresh data when the dropdown opens. */
      refresh(): void {
        void _queryClient.invalidateQueries({
          queryKey: notificationQueryKeys.all(),
        });
      },

      /** Clicking a notification marks it as read. */
      async markRead(id: string): Promise<void> {
        const item = store.notifications().find((n) => n.id === id);
        if (!item || item.read) return;
        if (store.isGuest()) {
          patchState(store, { readIds: unique([...store.readIds(), id]) });
          return;
        }
        await optimistic(markItemsRead(new Set([id])), () => _api.markRead(id));
      },

      /**
       * Marks one message read by id, also when it is not in the bell's list
       * (an old message of the inbox view). Always calls the API; the counter
       * drops by one only when the message was unread; the bell list and the
       * inbox views are patched at once and restored when the request fails;
       * the caller reports the failure (no global snackbar).
       */
      async markReadById(id: string): Promise<void> {
        if (store.isGuest()) return;
        const known = [
          ...(_queryClient.getQueryData<NotificationDto[]>(listKey()) ?? []),
          ...snapshotInbox().flatMap(([, data]) => inboxItems(data)),
        ].filter((item) => item.id === id);
        const wasUnread = known.some((item) => !item.read);
        const previousList =
          _queryClient.getQueryData<NotificationDto[]>(listKey());
        const previousCount = _queryClient.getQueryData<number>(countKey);
        const inboxBefore = snapshotInbox();
        const change = markItemsRead(new Set([id]));
        if (previousList) {
          _queryClient.setQueryData(listKey(), change(previousList));
        }
        patchInbox(change);
        if (wasUnread && previousCount !== undefined) {
          _queryClient.setQueryData(countKey, Math.max(0, previousCount - 1));
        }
        try {
          await _api.markRead(id, true);
        } catch (error) {
          _queryClient.setQueryData(listKey(), previousList);
          _queryClient.setQueryData(countKey, previousCount);
          restoreInbox(inboxBefore);
          throw error;
        }
      },

      /**
       * The trash button of the inbox: hides one message for this account
       * only, also when it is not in the bell's list (an old message). The
       * bell list and the inbox views are patched at once (the unread counter
       * drops by one only for an unread message) and restored when the
       * request fails; the caller reports the failure (no global snackbar).
       * On success "Cofnij" is offered (`lastRemoved`).
       */
      async removeById(id: string): Promise<void> {
        if (store.isGuest()) return;
        const known = [
          ...(_queryClient.getQueryData<NotificationDto[]>(listKey()) ?? []),
          ...snapshotInbox().flatMap(([, data]) => inboxItems(data)),
        ].filter((item) => item.id === id);
        const wasUnread = known.some((item) => !item.read);
        const previousList =
          _queryClient.getQueryData<NotificationDto[]>(listKey());
        const previousCount = _queryClient.getQueryData<number>(countKey);
        const inboxBefore = snapshotInbox();
        const change = (items: NotificationDto[]) =>
          items.filter((item) => item.id !== id);
        if (previousList) {
          _queryClient.setQueryData(listKey(), change(previousList));
        }
        patchInbox(change);
        if (wasUnread && previousCount !== undefined) {
          _queryClient.setQueryData(countKey, Math.max(0, previousCount - 1));
        }
        try {
          await _api.remove(id, true);
        } catch (error) {
          _queryClient.setQueryData(listKey(), previousList);
          _queryClient.setQueryData(countKey, previousCount);
          restoreInbox(inboxBefore);
          throw error;
        }
        patchState(store, { lastRemoved: [id] });
      },

      async markAllRead(filter: NotificationFilter): Promise<void> {
        const ids = idsOf(filter);
        if (store.isGuest()) {
          patchState(store, { readIds: unique([...store.readIds(), ...ids]) });
          return;
        }
        await optimistic(markItemsRead(new Set(ids)), () =>
          _api.markAllRead(filter),
        );
      },

      /** The trash button of one notification. */
      async remove(id: string): Promise<void> {
        if (store.isGuest()) {
          patchState(store, {
            hiddenIds: unique([...store.hiddenIds(), id]),
            lastRemoved: [id],
          });
          return;
        }
        await optimistic(
          (items) => items.filter((item) => item.id !== id),
          () => _api.remove(id),
        );
        patchState(store, { lastRemoved: [id] });
      },

      /** "Usuń wszystkie" in the current tab (after the confirmation). */
      async removeAll(filter: NotificationFilter): Promise<void> {
        const ids = idsOf(filter);
        if (store.isGuest()) {
          patchState(store, {
            hiddenIds: unique([...store.hiddenIds(), ...ids]),
            lastRemoved: ids,
          });
          return;
        }
        let deleted: string[] = ids;
        await optimistic(
          (items) => items.filter((item) => !matchesFilter(item, filter)),
          async () => {
            deleted = await _api.removeAll(filter);
          },
        );
        patchState(store, { lastRemoved: deleted });
      },

      /**
       * "Cofnij": brings back what the last deletion removed. The action stays
       * (`lastRemoved`) until the server confirms; on a failure it stays for
       * another try. A second press while a request runs does nothing.
       */
      async undoRemove(): Promise<void> {
        const ids = store.lastRemoved();
        if (!ids || store.undoing()) return;
        if (store.isGuest()) {
          const restored = new Set(ids);
          patchState(store, {
            lastRemoved: null,
            hiddenIds: store.hiddenIds().filter((id) => !restored.has(id)),
          });
          return;
        }
        patchState(store, { undoing: true });
        try {
          await _api.restore(ids);
          // Another deletion may have replaced the action meanwhile.
          if (store.lastRemoved() === ids)
            patchState(store, { lastRemoved: null });
        } finally {
          patchState(store, { undoing: false });
          await _queryClient.invalidateQueries({
            queryKey: notificationQueryKeys.all(),
          });
        }
      },

      /**
       * SSE `notificationCreated`: the new notification goes on top of the
       * list (when loaded) and an unread one raises the counter.
       */
      applyCreated(item: NotificationDto): void {
        const audience = store._audience();
        if (audience === null) return;
        let added = false;
        _queryClient.setQueryData<NotificationDto[]>(
          notificationQueryKeys.list(audience),
          (items) => {
            if (!items || items.some((n) => n.id === item.id)) return items;
            added = true;
            return [item, ...items];
          },
        );
        if (audience === 'user' && !item.read && added) {
          _queryClient.setQueryData<number>(countKey, (count) =>
            count === undefined ? count : count + 1,
          );
        }
      },

      /**
       * SSE `notificationStateChanged` (signed-in user only): the same
       * change as on the other tab, and the server's counter.
       */
      applyStateChange(change: NotificationStateChangedDto): void {
        const ids = new Set(change.ids);
        if (change.action === 'restored') {
          void _queryClient.invalidateQueries({ queryKey: listKey() });
          void _queryClient.invalidateQueries({
            queryKey: inboxQueryKeys.all(),
          });
        } else {
          patchInbox(
            change.action === 'deleted'
              ? (items) => items.filter((item) => !ids.has(item.id))
              : markItemsRead(ids),
          );
          _queryClient.setQueryData<NotificationDto[]>(listKey(), (items) => {
            if (!items) return items;
            return change.action === 'deleted'
              ? items.filter((item) => !ids.has(item.id))
              : markItemsRead(ids)(items);
          });
        }
        _queryClient.setQueryData(countKey, change.unreadCount);
      },

      /**
       * SSE `notificationWithdrawn`: the announcement disappears from every
       * list; an unread one no longer counts.
       */
      applyWithdrawn(id: string): void {
        let unreadRemoved = false;
        for (const audience of AUDIENCES) {
          _queryClient.setQueryData<NotificationDto[]>(
            notificationQueryKeys.list(audience),
            (items) => {
              const item = items?.find((n) => n.id === id);
              if (!items || !item) return items;
              if (audience === 'user' && !item.read) unreadRemoved = true;
              return items.filter((n) => n.id !== id);
            },
          );
        }
        patchInbox((items) => items.filter((n) => n.id !== id));
        if (unreadRemoved) {
          _queryClient.setQueryData<number>(countKey, (count) =>
            count === undefined ? count : Math.max(0, count - 1),
          );
        }
      },

      /** The next action ends the "Cofnij" offer. */
      clearUndo(): void {
        patchState(store, { lastRemoved: null });
      },
    };
  }),
  withHooks({
    onInit(store) {
      effect(() => {
        storeGuestState({
          readIds: store.readIds(),
          hiddenIds: store.hiddenIds(),
        });
      });
    },
  }),
);

/** Instance type of the store (for parameters and fields). */
export type NotificationStore = InstanceType<typeof NotificationStore>;
