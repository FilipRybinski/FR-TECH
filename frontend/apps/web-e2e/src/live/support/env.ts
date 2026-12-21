import path from 'node:path';

/** Local stack: nginx `web` (8080), mail-pickup directory of the Mailer, evidence folder. Overridable by environment. */
export const BASE = process.env['LIVE_BASE_URL'] ?? 'http://localhost:8080';
export const PICKUP =
  process.env['LIVE_PICKUP'] ?? 'Y:/MyApp/deploy/local/mail-pickup';
export const MOCKUP =
  process.env['LIVE_MOCKUP'] ??
  'C:/Users/rybci/OpenBot/Shared/FR-TECH-Audit/makiety-M1/index.html';
/** Photo drop acceptance: accepted mockup and the folder with the screenshot pairs. */
export const MOCKUP_PHOTOS = {
  file:
    process.env['LIVE_MOCKUP_PHOTOS'] ??
    'C:/Users/rybci/OpenBot/Shared/FR-TECH-Audit/makiety-zdjecia/index.html',
  out:
    process.env['PHOTO_OUT'] ??
    'C:/Users/rybci/OpenBot/Shared/FR-TECH-Audit/zdjecia-zrzuty',
};
export const EVIDENCE =
  process.env['LIVE_EVIDENCE'] ?? path.resolve('m1-evidence');
export const PASSWORD = 'Synthetic-Pass-1!';
const NEW_PASSWORD = 'Another-Pass-22!';
export const TERMS_VERSION = '2026-12-07';

export type Lang = 'pl' | 'en';
export type Theme = 'light' | 'dark';
export const WIDTHS = [320, 768, 1280] as const;
const LANGS: readonly Lang[] = ['pl', 'en'];
export const THEMES: readonly Theme[] = ['light', 'dark'];
