import {
  ACCOUNT_RULES,
  hasControlCharacters,
} from '@myapp/account/data-access';
import * as z from 'zod/mini';

import type { SettingsKey } from '../settings-keys';

/** A validation message is a translation key; this keeps it typed. */
const message = (key: SettingsKey): string => key;

/** First name or surname: the backend rule `PersonName` (§ 3a). */
const nameField = (required: SettingsKey) =>
  z.string().check(
    z.trim(),
    z.minLength(1, message(required)),
    z.maxLength(ACCOUNT_RULES.nameMax, message('settings.errors.length')),
    z.refine((value) => !hasControlCharacters(value), {
      error: message('settings.errors.invalidCharacters'),
    }),
  );

export const profileSchema = z.object({
  name: nameField('settings.errors.nameRequired'),
  surname: nameField('settings.errors.surnameRequired'),
});
export type ProfileModel = z.input<typeof profileSchema>;

/** Message of a field error the backend reported (its code). */
export function profileServerErrorKey(
  field: keyof ProfileModel,
  code: string,
): SettingsKey {
  switch (code) {
    case 'NotEmpty':
      return field === 'name'
        ? 'settings.errors.nameRequired'
        : 'settings.errors.surnameRequired';
    case 'MaximumLength':
      return 'settings.errors.length';
    case 'INVALID_CHARACTERS':
      return 'settings.errors.invalidCharacters';
    default:
      return 'settings.errors.generic';
  }
}
