import { unsavedChangesGuard } from './edit/unsaved-guard';
import type { Route } from '@angular/router';
import { provideI18nScope } from '@fr-tech/shared/util-i18n';

import { PHOTO_DROP_SCOPE } from './photo-drop-keys';

/**
 * Routes of /app/photo-drop (organizer). The dashboard protects them with
 * `moduleGuard('photo-drop', 'photoDrop')`: flag on and module not taken away.
 */
export const photoDropRoutes: Route[] = [
  {
    path: '',
    providers: [
      provideI18nScope(PHOTO_DROP_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    children: [
      {
        path: '',
        pathMatch: 'full',
        title: 'titles.photoDrop',
        loadComponent: () =>
          import('./list/events-page').then((m) => m.EventsPage),
      },
      {
        path: 'new',
        title: 'titles.photoDropNew',
        loadComponent: () =>
          import('./wizard/wizard-page').then((m) => m.WizardPage),
      },
      {
        path: 'clouds',
        title: 'titles.photoDropClouds',
        loadComponent: () =>
          import('./guide/cloud-guide-page').then((m) => m.CloudGuidePage),
      },
      {
        path: ':eventId',
        title: 'titles.photoDropEvent',
        loadComponent: () =>
          import('./detail/event-detail-page').then((m) => m.EventDetailPage),
      },
      {
        path: ':eventId/edit',
        title: 'titles.photoDropEdit',
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () =>
          import('./edit/event-edit-page').then((m) => m.EventEditPage),
      },
      {
        path: ':eventId/connect',
        title: 'titles.photoDropEdit',
        loadComponent: () =>
          import('./connect/connect-page').then((m) => m.ConnectPage),
      },
      {
        path: ':eventId/share',
        title: 'titles.photoDropShare',
        loadComponent: () =>
          import('./share-panel/share-page').then((m) => m.SharePage),
      },
      {
        path: ':eventId/poster',
        title: 'titles.photoDropPoster',
        loadComponent: () =>
          import('./poster/poster-page').then((m) => m.PosterPage),
      },
    ],
  },
];
