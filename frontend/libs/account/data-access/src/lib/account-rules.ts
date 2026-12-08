/**
 * Field rules shared with the backend (docs/archive/ACCOUNT-SETTINGS.md § 3a): the
 * forms check the same limits before sending, the backend checks them again.
 */
export const ACCOUNT_RULES: Readonly<{
  nameMax: number;
  emailMax: number;
  passwordMin: number;
  passwordMax: number;
  currentPasswordMax: number;
}> = {
  nameMax: 50,
  emailMax: 254,
  passwordMin: 8,
  passwordMax: 128,
  currentPasswordMax: 1024,
};

/** Control characters (tab, new line...): backend code `INVALID_CHARACTERS`. */
export function hasControlCharacters(value: string): boolean {
  return /\p{Cc}/u.test(value);
}

/** Without spaces ("123 456" as the apps show the code). */
export function compactCode(value: string): string {
  return value.replace(/\s+/g, '');
}

/** A code of the authenticator app: 6 digits. */
export function isAppCode(value: string): boolean {
  return /^\d{6}$/.test(compactCode(value));
}

/** A recovery code `xxxx-xxxx` (any case, dash optional). */
export function isRecoveryCode(value: string): boolean {
  return /^[a-z0-9]{4}-?[a-z0-9]{4}$/i.test(compactCode(value));
}

/** The word typed to confirm a deletion (D-U8): `USUŃ` or `DELETE`, any case. */
export function isDeleteConfirmation(value: string): boolean {
  const word = value.trim().toUpperCase();
  return word === 'USUŃ' || word === 'DELETE';
}
