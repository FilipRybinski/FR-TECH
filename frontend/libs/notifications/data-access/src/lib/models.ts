import type * as z from 'zod/mini';

import type {
  notificationSchema,
  notificationStateChangeSchema,
} from './schemas';

/**
 * One notification of the bell (SPEC § 4.6): an application update or a
 * message from the administrator (user-to-user messages were removed on
 * 2026-12-06, docs/archiwum/PORZADKI-I-SESJA.md § 2).
 */
export type AppNotification = z.infer<typeof notificationSchema>;

/** One page of the signed-in user's list; `nextCursor` is null on the last one. */
export interface NotificationPage {
  items: AppNotification[];
  nextCursor: string | null;
}

/** A change of the bell made on another tab or device (SignalR). */
export type NotificationStateChange = z.infer<
  typeof notificationStateChangeSchema
>;

/** Tabs of the panel: Wszystkie / Aktualizacje / Od administratora (backend `filter`, key `messages`). */
export type NotificationFilter = 'all' | 'updates' | 'messages';

export const NOTIFICATION_FILTERS: readonly NotificationFilter[] = [
  'all',
  'updates',
  'messages',
];

/** True when the notification belongs to the tab. */
export function matchesFilter(
  notification: AppNotification,
  filter: NotificationFilter,
): boolean {
  switch (filter) {
    case 'all':
      return true;
    case 'updates':
      return notification.type === 'update';
    case 'messages':
      return notification.type === 'admin';
  }
}
