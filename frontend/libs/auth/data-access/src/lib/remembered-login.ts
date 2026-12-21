/** localStorage key of the address "Zapamiętaj mnie" keeps for the login form (password and code tabs). */
export const REMEMBERED_LOGIN_EMAIL = 'frtech.login.email';

/** The remembered address and with it the "Zapamiętaj mnie" state (it is on while an address is kept). */
export function readRememberedLoginEmail(): string {
  try {
    return globalThis.localStorage?.getItem(REMEMBERED_LOGIN_EMAIL) ?? '';
  } catch {
    return '';
  }
}

/** Keeps the address for the next visit, or forgets it (`null`). */
export function writeRememberedLoginEmail(email: string | null): void {
  try {
    if (email) {
      globalThis.localStorage?.setItem(REMEMBERED_LOGIN_EMAIL, email);
    } else {
      globalThis.localStorage?.removeItem(REMEMBERED_LOGIN_EMAIL);
    }
  } catch {
    // Storage may be disabled by the browser. The session still works.
  }
}
