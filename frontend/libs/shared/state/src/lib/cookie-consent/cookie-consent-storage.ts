/**
 * The visitor's choice about optional browser storage (cookie banner).
 * Only `functional` is optional: the app has no analytics or marketing
 * storage. Necessary storage (session, theme, language, PhotoDrop queue...)
 * does not depend on it; the list lives on the /terms page (`#cookies`).
 */
export interface CookieConsent {
  /** Remember UI state that only saves clicks (sidebar, layout cache, read announcements). */
  functional: boolean;
  /** ISO time of the decision. */
  decidedAt: string;
}

/** localStorage key of the decision (listed on /terms). */
export const COOKIE_CONSENT_KEY = 'cookie-consent';
/** Bump when the categories change: everyone is asked again. */
const CONSENT_VERSION = 1;
/** Asked again after a year, as most sites do. */
const CONSENT_MAX_AGE_MS = 365 * 24 * 60 * 60 * 1000;

/**
 * Keys written only with functional consent; removed when it is refused.
 * Kept here so the banner can clear them; the writers check
 * `functionalStorageAllowed()` before writing.
 */
const FUNCTIONAL_KEYS: readonly string[] = [
  'sidebar.collapsed',
  'notifications.read',
  'notifications.hidden',
];
const FUNCTIONAL_PREFIXES: readonly string[] = ['fr-dashboard:'];

/** The stored decision, or null when there is none (or it is outdated). */
export function readCookieConsent(now = Date.now()): CookieConsent | null {
  try {
    const raw = localStorage.getItem(COOKIE_CONSENT_KEY);
    if (!raw) return null;
    const value: unknown = JSON.parse(raw);
    if (
      typeof value === 'object' &&
      value !== null &&
      'version' in value &&
      value.version === CONSENT_VERSION &&
      'functional' in value &&
      typeof value.functional === 'boolean' &&
      'decidedAt' in value &&
      typeof value.decidedAt === 'string'
    ) {
      const decided = Date.parse(value.decidedAt);
      if (Number.isNaN(decided) || now - decided > CONSENT_MAX_AGE_MS) {
        return null;
      }
      return { functional: value.functional, decidedAt: value.decidedAt };
    }
  } catch {
    // Storage unavailable or broken: ask again.
  }
  return null;
}

export function writeCookieConsent(consent: CookieConsent): void {
  try {
    localStorage.setItem(
      COOKIE_CONSENT_KEY,
      JSON.stringify({ version: CONSENT_VERSION, ...consent }),
    );
  } catch {
    // Private mode etc.: the banner shows again next time.
  }
  if (!consent.functional) clearFunctionalStorage();
}

/** Functional storage may be written: only after the visitor accepted it. */
export function functionalStorageAllowed(): boolean {
  return readCookieConsent()?.functional === true;
}

function clearFunctionalStorage(): void {
  try {
    FUNCTIONAL_KEYS.forEach((key) => localStorage.removeItem(key));
    const prefixed: string[] = [];
    for (let i = 0; i < localStorage.length; i++) {
      const key = localStorage.key(i);
      if (key && FUNCTIONAL_PREFIXES.some((prefix) => key.startsWith(prefix))) {
        prefixed.push(key);
      }
    }
    prefixed.forEach((key) => localStorage.removeItem(key));
  } catch {
    // Nothing to clear without storage.
  }
}
