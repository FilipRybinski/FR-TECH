/** URL paths of the app (English, shared across domains). */
type AppPath =
  | '/'
  | '/cv'
  | '/terms'
  | '/login'
  | '/register'
  | '/forgot-password'
  | '/confirm-email'
  | '/reset-password'
  | '/unsubscribe'
  | '/app'
  | '/app/dashboard'
  | '/app/preferences'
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
  /** Target of the link in the confirmation e-mail: keep in sync with the backend (AccountLinksConfiguration). */
  confirmEmail: AppPath;
  /** Target of the link in the password reset e-mail: keep in sync with the backend. */
  resetPassword: AppPath;
  /** Target of the link in notification e-mails: keep in sync with the backend. */
  unsubscribe: AppPath;
  app: AppPath;
  /** Start page of a signed-in user (after login, instead of the landing page). */
  dashboard: AppPath;
  preferences: AppPath;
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
  confirmEmail: '/confirm-email',
  resetPassword: '/reset-password',
  unsubscribe: '/unsubscribe',
  app: '/app',
  dashboard: '/app/dashboard',
  preferences: '/app/preferences',
  photoDrop: '/app/photo-drop',
  photoDropNew: '/app/photo-drop/new',
  photoDropClouds: '/app/photo-drop/clouds',
  guestUpload: '/e',
};

/** In-page anchors (fragments) of the public pages. */
export type AppFragment =
  'modules' | 'how-it-works' | 'idea' | 'contact' | 'privacy' | 'cookies';
