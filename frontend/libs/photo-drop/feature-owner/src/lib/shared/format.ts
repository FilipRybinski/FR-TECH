/** Locale of Intl formatting for the active language. */
export function intlLocale(lang: string): string {
  return lang === 'en' ? 'en-GB' : 'pl-PL';
}

/** `YYYY-MM-DD` event date → "sob., 13 grudnia 2026". */
export function formatEventDate(
  date: string | null,
  lang: string,
  weekday = true,
): string | null {
  if (!date) return null;
  const [y, m, d] = date.split('-').map(Number);
  return new Date(y, m - 1, d).toLocaleDateString(intlLocale(lang), {
    weekday: weekday ? 'short' : undefined,
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  });
}

/** UTC ISO → "14.12, 23:59" in the user's zone. */
export function formatShort(iso: string | null, lang: string): string {
  if (!iso) return '';
  return new Date(iso).toLocaleString(intlLocale(lang), {
    day: '2-digit',
    month: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  });
}

/** UTC ISO → "23:59" in the user's zone. */
export function formatTime(iso: string | null, lang: string): string {
  if (!iso) return '';
  return new Date(iso).toLocaleTimeString(intlLocale(lang), {
    hour: '2-digit',
    minute: '2-digit',
  });
}

/** UTC ISO → "13 paź 2026, 21:00" (month abbreviated). */
export function formatLongDateTime(iso: string | null, lang: string): string {
  if (!iso) return '';
  return new Date(iso).toLocaleString(intlLocale(lang), {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

/** UTC ISO → "14.12.2026, 23:59". */
export function formatDateTime(iso: string | null, lang: string): string {
  if (!iso) return '';
  return new Date(iso).toLocaleString(intlLocale(lang), {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

const WARSAW = 'Europe/Warsaw';

/**
 * UTC ISO → "15 grudnia 2026, 18:00 (czas polski, CET)". The zone is always
 * Europe/Warsaw and CET/CEST is taken for that very instant (a reminder
 * moment is not "end minus one calendar day").
 */
export function formatWarsaw(iso: string, lang: string): string {
  const instant = new Date(iso);
  const day = instant.toLocaleDateString(intlLocale(lang), {
    timeZone: WARSAW,
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  });
  const time = instant.toLocaleTimeString('en-GB', {
    timeZone: WARSAW,
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  });
  const zone =
    new Intl.DateTimeFormat('en-GB', {
      timeZone: WARSAW,
      timeZoneName: 'short',
    })
      .formatToParts(instant)
      .find((part) => part.type === 'timeZoneName')?.value ?? 'CET';
  const label = lang === 'en' ? 'Polish time' : 'czas polski';
  return `${day}, ${time} (${label}, ${zone})`;
}

/** `datetime-local` value (user zone) ↔ UTC ISO. */
export function toLocalInput(iso: string | null): string {
  if (!iso) return '';
  const date = new Date(iso);
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

export function fromLocalInput(value: string): string | null {
  return value ? new Date(value).toISOString() : null;
}

/** "zbiorka-wesele-ani-i-tomka-qr.png" */
export function qrFileName(name: string, ext: 'png' | 'svg'): string {
  const slug = name
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .replace(/ł/g, 'l')
    .replace(/Ł/g, 'L')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '')
    .slice(0, 40);
  return `zbiorka-${slug || 'wydarzenie'}-qr.${ext}`;
}

/** The guest URL without the scheme, for the poster ("fr-tech.pl/e/K7M2…"). */
export function shortUrl(url: string): string {
  return url.replace(/^https?:\/\//, '');
}

/** Text of the input, textarea or select that fired the event. */
export function eventValue(event: Event): string {
  const target = event.target;
  return target instanceof HTMLInputElement ||
    target instanceof HTMLTextAreaElement ||
    target instanceof HTMLSelectElement
    ? target.value
    : '';
}
