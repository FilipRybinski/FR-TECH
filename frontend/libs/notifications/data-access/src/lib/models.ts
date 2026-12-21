import type { NotificationDto } from '@fr-tech/shared/util-api-contracts/notification/types';

/** Tabs of the panel: Wszystkie / Aktualizacje / Od administratora (backend `filter`, key `messages`). */
export type NotificationFilter = 'all' | 'updates' | 'messages';

export const NOTIFICATION_FILTERS: readonly NotificationFilter[] = [
  'all',
  'updates',
  'messages',
];

/** Filter of the inbox view (`/app/notifications`): all messages or unread only. */
export type InboxStatus = 'all' | 'unread';

export const INBOX_STATUSES: readonly InboxStatus[] = ['all', 'unread'];

/** True when the notification belongs to the tab. */
export function matchesFilter(
  notification: NotificationDto,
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
