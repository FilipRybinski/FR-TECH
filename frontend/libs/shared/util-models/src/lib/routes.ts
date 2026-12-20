/** URL paths of the app (English, shared across domains). */
type AppPath =
  | '/'
  | '/cv'
  | '/terms'
  | '/login'
  | '/register'
  | '/forgot-password'
  | '/complete-sign-up'
  | '/reset-password'
  | '/unsubscribe'
  | '/disable-two-factor'
  | '/not-me'
  | '/link-google'
  | '/google-failed'
  | '/confirm-email-change'
  | '/confirm-account-action'
  | '/app'
  | '/app/dashboard'
  | '/app/preferences'
  | '/app/notifications'
  | '/app/settings'
  | '/app/settings/profile'
  | '/app/settings/security'
  | '/app/settings/account'
  | '/app/photo-drop'
  | '/app/photo-drop/new'
  | '/app/photo-drop/clouds'
  | '/e';

export interface AppPaths {
  home: AppPath;
  cv: AppPath;
  /** Regulamin with the privacy (`#privacy`) and cookies (`#cookies`) sections. */
  terms: AppPath;
  login: AppPath;
  register: AppPath;
  forgotPassword: AppPath;
  /** Target of the link in the registration e-mail (token in `#token=`): keep in sync with the backend (AccountLinksConfiguration). */
  completeSignUp: AppPath;
  /** Target of the link in the password reset e-mail: keep in sync with the backend. */
  resetPassword: AppPath;
  /** Target of the link in notification e-mails: keep in sync with the backend. */
  unsubscribe: AppPath;
  /** Link in the "no second step" e-mail (token in `#token=`): keep in sync with the backend. */
  disableTwoFactor: AppPath;
  /** "Not me" link in security e-mails (token in `#token=`): keep in sync with the backend. */
  notMe: AppPath;
  /** Connecting Google to an existing account: the owner signs in first (docs/ARCHITECTURE.md D-U6). Backend redirect target. */
  linkGoogle: AppPath;
  /** Google sign-in failed: backend redirect target. */
  googleFailed: AppPath;
  /** Link to the new address after an e-mail change (D-U3): keep in sync with the backend. */
  confirmEmailChange: AppPath;
  /** Link confirming deactivation / deletion of an account without a password (D-U8): keep in sync with the backend. */
  confirmAccountAction: AppPath;
  app: AppPath;
  /** Start page of a signed-in user (after login, instead of the landing page). */
  dashboard: AppPath;
  preferences: AppPath;
  /** Inbox of the messages the administration sent to the user (not a module, decision D6). */
  notifications: AppPath;
  /** Account settings (docs/ARCHITECTURE.md § 3.2): tabs `profile`, `security`. */
  settings: AppPath;
  settingsProfile: AppPath;
  /** Target of the Google linking redirect (`?google=linked|failed`): keep in sync with the backend. */
  settingsSecurity: AppPath;
  /** Deactivation and deletion (D-U8). */
  settingsAccount: AppPath;
  /** "Zbiórka zdjęć" (PhotoDrop): list of events; `/:eventId`, `/:eventId/edit`, `/:eventId/poster` below it. */
  photoDrop: AppPath;
  photoDropNew: AppPath;
  /** "Jak połączyć chmurę" (instructions only), query `provider`. */
  photoDropClouds: AppPath;
  /** Guest page of a photo collection: `/e/:code` (link and QR code; keep in sync with PhotoDrop `PublicBaseUrl`). */
  guestUpload: AppPath;
}

export const APP_PATHS: Readonly<AppPaths> = {
  home: '/',
  cv: '/cv',
  terms: '/terms',
  login: '/login',
  register: '/register',
  forgotPassword: '/forgot-password',
  completeSignUp: '/complete-sign-up',
  resetPassword: '/reset-password',
  unsubscribe: '/unsubscribe',
  disableTwoFactor: '/disable-two-factor',
  notMe: '/not-me',
  linkGoogle: '/link-google',
  googleFailed: '/google-failed',
  confirmEmailChange: '/confirm-email-change',
  confirmAccountAction: '/confirm-account-action',
  app: '/app',
  dashboard: '/app/dashboard',
  preferences: '/app/preferences',
  notifications: '/app/notifications',
  settings: '/app/settings',
  settingsProfile: '/app/settings/profile',
  settingsSecurity: '/app/settings/security',
  settingsAccount: '/app/settings/account',
  photoDrop: '/app/photo-drop',
  photoDropNew: '/app/photo-drop/new',
  photoDropClouds: '/app/photo-drop/clouds',
  guestUpload: '/e',
};

/** In-page anchors (fragments) of the public pages. */
export type AppFragment =
  'modules' | 'how-it-works' | 'contact' | 'privacy' | 'cookies';
