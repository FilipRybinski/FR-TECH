import type { NotificationDto } from '@fr-tech/shared/util-api-contracts/notification/types';
import type { Language } from '@fr-tech/shared/util-models';

/** "14 gru 2026, 12:06" / "Dec 14, 2026, 12:06 PM": absolute date in the UI language, local time zone. */
export function formatInboxDate(iso: string, language: Language): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  return new Intl.DateTimeFormat(language, {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  }).format(date);
}

/** What an inbox item is, for its badge: an app update, a public announcement or a personal administrator message. */
export type InboxKind = 'update' | 'announcement' | 'message';

export function inboxKind(
  item: Pick<NotificationDto, 'type' | 'audience'>,
): InboxKind {
  if (item.type === 'update') return 'update';
  return item.audience === 'public' ? 'announcement' : 'message';
}
