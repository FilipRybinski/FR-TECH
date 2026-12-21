import { scopedKeyGuard } from '@fr-tech/shared/util-i18n';
import type { ScopedKey } from '@fr-tech/shared/util-models';

import settingsPl from '../i18n/pl.json';

/** Translation scope of the account settings (`/app/settings`). */
export const SETTINGS_SCOPE = 'settings';
export type SettingsKey = ScopedKey<typeof SETTINGS_SCOPE, typeof settingsPl>;

/** Type guard for SettingsKey, checked against the translation file. */
export const isSettingsKey = scopedKeyGuard(SETTINGS_SCOPE, settingsPl);
