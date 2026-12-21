import type { AppFragment } from '@fr-tech/shared/util-models';

import { isLegalKey, type LegalKey } from './legal-keys';

type SectionId =
  | 'general'
  | 'definitions'
  | 'requirements'
  | 'account'
  | 'rules'
  | 'notifications'
  | 'dashboard'
  | 'photoDrop'
  | 'privacy'
  | 'cookies'
  | 'liability'
  | 'complaints'
  | 'changes';

export interface TermsSection {
  /** Element id: the anchors other pages link to are AppFragments. */
  anchor: AppFragment | `section-${number}`;
  /** § number. */
  number: number;
  title: LegalKey;
  paragraphs: readonly LegalKey[];
  /** The cookies section shows the storage table and the settings button. */
  cookies: boolean;
}

/** Sections in order, with how many paragraphs (`p1`…`pN`) each has. */
const SECTIONS: readonly (readonly [SectionId, number])[] = [
  ['general', 4],
  ['definitions', 7],
  ['requirements', 3],
  ['account', 7],
  ['rules', 4],
  ['notifications', 3],
  ['dashboard', 2],
  ['photoDrop', 8],
  ['privacy', 7],
  ['cookies', 4],
  ['liability', 4],
  ['complaints', 3],
  ['changes', 4],
];

/** Sections linked from other pages keep a stable anchor. */
const ANCHORS: Partial<Record<SectionId, AppFragment>> = {
  privacy: 'privacy',
  cookies: 'cookies',
};

export const TERMS_SECTIONS: readonly TermsSection[] = SECTIONS.map(
  ([id, count], index): TermsSection => ({
    anchor: ANCHORS[id] ?? `section-${index + 1}`,
    number: index + 1,
    title: `legal.sections.${id}.title`,
    paragraphs: Array.from(
      { length: count },
      (_, i) => `legal.sections.${id}.p${i + 1}`,
    ).filter(isLegalKey),
    cookies: id === 'cookies',
  }),
);

type StorageType =
  'cookie' | 'localStorage' | 'sessionStorage' | 'indexedDb' | 'cacheStorage';
type StorageCategory = 'necessary' | 'functional';
type RowId =
  | 'token'
  | 'refreshToken'
  | 'browserId'
  | 'googleSignIn'
  | 'googleLink'
  | 'reauth'
  | 'consent'
  | 'themeLanguage'
  | 'loginEmail'
  | 'photoDropDevice'
  | 'photoDropPin'
  | 'photoDropDraft'
  | 'uploadQueue'
  | 'appCache'
  | 'sidebar'
  | 'dashboardLayout'
  | 'guestNotifications';

export interface StorageRow {
  /** Exact name in the browser (for checking in DevTools). */
  name: string;
  type: LegalKey;
  category: LegalKey;
  functional: boolean;
  purpose: LegalKey;
  lifetime: LegalKey;
}

/**
 * Everything the app stores in the browser. Keep in sync with the code: a new
 * cookie or storage key needs a row here, and a functional one also a check
 * of `functionalStorageAllowed()` (@fr-tech/shared/state).
 */
const ROWS: readonly (readonly [
  RowId,
  string,
  StorageType,
  StorageCategory,
])[] = [
  ['token', 'token', 'cookie', 'necessary'],
  ['refreshToken', 'refresh_token', 'cookie', 'necessary'],
  ['browserId', 'browser_id', 'cookie', 'necessary'],
  ['googleSignIn', '__Host-frtech-google', 'cookie', 'necessary'],
  ['googleLink', '__Host-frtech-google-link', 'cookie', 'necessary'],
  ['reauth', '__Host-frtech-reauth', 'cookie', 'necessary'],
  ['consent', 'cookie-consent', 'localStorage', 'necessary'],
  ['themeLanguage', 'theme, lang, textScale', 'localStorage', 'necessary'],
  ['loginEmail', 'frtech.login.email', 'localStorage', 'necessary'],
  ['photoDropDevice', 'fr-photodrop-device', 'localStorage', 'necessary'],
  ['photoDropPin', 'fr-photodrop-pin:*', 'sessionStorage', 'necessary'],
  ['photoDropDraft', 'fr-photo-drop-draft', 'sessionStorage', 'necessary'],
  ['uploadQueue', 'fr-photo-drop', 'indexedDb', 'necessary'],
  ['appCache', 'ngsw:*', 'cacheStorage', 'necessary'],
  ['sidebar', 'sidebar.collapsed', 'localStorage', 'functional'],
  ['dashboardLayout', 'fr-dashboard:*', 'localStorage', 'functional'],
  [
    'guestNotifications',
    'notifications.read, notifications.hidden',
    'localStorage',
    'functional',
  ],
];

export const STORAGE_ROWS: readonly StorageRow[] = ROWS.map(
  ([id, name, type, category]): StorageRow => ({
    name,
    type: `legal.table.types.${type}`,
    category: `legal.table.categories.${category}`,
    functional: category === 'functional',
    purpose: `legal.table.rows.${id}.purpose`,
    lifetime: `legal.table.rows.${id}.lifetime`,
  }),
);
