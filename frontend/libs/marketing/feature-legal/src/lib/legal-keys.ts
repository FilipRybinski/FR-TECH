import { scopedKeyGuard } from '@fr-tech/shared/util-i18n';
import type { ScopedKey } from '@fr-tech/shared/util-models';

import legalPl from '../i18n/pl.json';

export const LEGAL_SCOPE = 'legal';
export type LegalKey = ScopedKey<typeof LEGAL_SCOPE, typeof legalPl>;

/** Type guard for LegalKey, checked against the translation file. */
export const isLegalKey = scopedKeyGuard(LEGAL_SCOPE, legalPl);
