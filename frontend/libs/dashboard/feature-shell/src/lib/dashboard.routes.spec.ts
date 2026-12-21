import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { signal } from '@angular/core';

import dashboardPl from '../i18n/pl.json';
import { dashboardRoutes } from './dashboard.routes';

describe('dashboardRoutes', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'app', children: dashboardRoutes }]),
        provideI18nTesting({ dashboard: dashboardPl }),
        {
          provide: AuthStore,
          useValue: {
            user: signal(null),
            isAdmin: signal(false),
            deniedModules: signal([]),
            logout: vi.fn(),
          },
        },
      ],
    });
  });

  it.each([
    ['/app', '/app/dashboard'],
    ['/app/preferences', '/app/preferences'],
    // The inbox is not a module: no guard, it stays where the bell sends the user.
    ['/app/notifications', '/app/notifications'],
    // An unknown address keeps its URL and shows "Nie ma takiej strony".
    ['/app/unknown', '/app/unknown'],
  ])('navigating to %s ends on %s', async (from, to) => {
    const router = TestBed.inject(Router);
    await router.navigateByUrl(from);
    expect(router.url).toBe(to);
  });
});
