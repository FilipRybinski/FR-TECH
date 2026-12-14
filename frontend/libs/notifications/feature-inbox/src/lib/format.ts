import type { Language } from '@myapp/shared/util-models';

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
