import { TestBed } from '@angular/core/testing';
import {
  convertToParamMap,
  type PartialMatchRouteSnapshot,
  PRIMARY_OUTLET,
  type Route,
  Router,
  UrlSegment,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { signal } from '@angular/core';
import {
  type FeatureFlag,
  FeatureFlags,
} from '@myapp/shared/data-access-feature-flags';

import { AuthStore } from './auth-store';
import {
  adminGuard,
  authGuard,
  featureGuard,
  guestGuard,
  moduleGuard,
  publicGuard,
  safeReturnUrl,
} from './guards';

function setup(
  authenticated: boolean,
  enabled: readonly FeatureFlag[] = ['dashboard'],
  admin = false,
  denied: readonly string[] = [],
) {
  const fakeFlags = {
    load: vi.fn(async () => ({
      dashboard: enabled.includes('dashboard'),
      management: enabled.includes('management'),
      photoDrop: enabled.includes('photoDrop'),
    })),
  };
  const status = signal<'unknown' | 'authenticated' | 'anonymous'>('unknown');
  const fakeStore = {
    status,
    isAuthenticated: () => status() === 'authenticated',
    isAdmin: () => status() === 'authenticated' && admin,
    deniedModules: () => denied,
    restoreSession: vi.fn(async () => {
      status.set(authenticated ? 'authenticated' : 'anonymous');
    }),
  };
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      { provide: AuthStore, useValue: fakeStore },
      { provide: FeatureFlags, useValue: fakeFlags },
    ],
  });
  return fakeStore;
}

const route: Route = {};
const snapshot: PartialMatchRouteSnapshot = {
  routeConfig: route,
  url: [],
  params: {},
  queryParams: {},
  fragment: null,
  data: {},
  outlet: PRIMARY_OUTLET,
  title: undefined,
  paramMap: convertToParamMap({}),
  queryParamMap: convertToParamMap({}),
};

const segments = (...paths: string[]) =>
  paths.map((path) => new UrlSegment(path, {}));

const run = (guard: typeof authGuard, segs: UrlSegment[]) =>
  TestBed.runInInjectionContext(() => guard(route, segs, snapshot));

/** The redirect of a guard result, as a string. */
async function redirectOf(result: ReturnType<typeof run>): Promise<string> {
  const value = await result;
  if (!(value instanceof UrlTree)) {
    throw new Error('expected a redirect');
  }
  return TestBed.inject(Router).serializeUrl(value);
}

describe('authGuard', () => {
  it('lets a signed-in user in', async () => {
    const store = setup(true);
    expect(await run(authGuard, segments('app', 'dashboard'))).toBe(true);
    expect(store.restoreSession).toHaveBeenCalledOnce();
  });

  it('sends a guest to the login page with a returnUrl', async () => {
    setup(false);
    expect(await redirectOf(run(authGuard, segments('app', 'files')))).toBe(
      '/login?returnUrl=%2Fapp%2Ffiles',
    );
  });
});

describe('guestGuard', () => {
  it('lets a guest in', async () => {
    setup(false);
    expect(await run(guestGuard, segments('login'))).toBe(true);
  });

  it('sends a signed-in user to the dashboard', async () => {
    setup(true);
    expect(await redirectOf(run(guestGuard, segments('login')))).toBe(
      '/app/dashboard',
    );
    expect(await redirectOf(run(guestGuard, segments()))).toBe(
      '/app/dashboard',
    );
  });

  it('keeps a signed-in user on the landing page while the panel is off', async () => {
    setup(true, []);
    expect(await run(guestGuard, segments())).toBe(true);
    expect(await redirectOf(run(guestGuard, segments('login')))).toBe('/');
  });
});

describe('publicGuard', () => {
  it('lets everyone in', async () => {
    setup(false);
    expect(await run(publicGuard, segments('cv'))).toBe(true);
  });
});

describe('featureGuard', () => {
  it('lets in while the flag is on', async () => {
    setup(false, ['photoDrop']);
    expect(await run(featureGuard('photoDrop'), segments('photo-drop'))).toBe(
      true,
    );
  });

  it('sends to the start page while the flag is off', async () => {
    setup(true, ['dashboard']);
    expect(await redirectOf(run(featureGuard('photoDrop'), segments()))).toBe(
      '/',
    );
  });
});

describe('adminGuard', () => {
  it('lets an administrator in while the `management` flag is on', async () => {
    setup(true, ['dashboard', 'management'], true);
    expect(await run(adminGuard, segments('admin'))).toBe(true);
  });

  it('sends an administrator to the dashboard while the flag is off', async () => {
    setup(true, ['dashboard'], true);
    expect(await redirectOf(run(adminGuard, segments('admin')))).toBe(
      '/app/dashboard',
    );
  });

  it('sends a user without the role to the dashboard', async () => {
    setup(true, ['dashboard', 'management'], false);
    expect(await redirectOf(run(adminGuard, segments('admin')))).toBe(
      '/app/dashboard',
    );
  });
});

describe('moduleGuard', () => {
  const photoDrop = moduleGuard('photo-drop', 'photoDrop');

  it('opens a module while its flag is on', async () => {
    setup(true, ['dashboard', 'photoDrop']);
    expect(await run(photoDrop, segments('photo-drop'))).toBe(true);
  });

  it('sends the user to the dashboard while the flag is off', async () => {
    setup(true, ['dashboard']);
    expect(await redirectOf(run(photoDrop, segments('photo-drop')))).toBe(
      '/app/dashboard',
    );
  });

  it('sends the user to the dashboard when an administrator took the module away', async () => {
    setup(true, ['dashboard', 'photoDrop'], false, ['photo-drop']);
    expect(await redirectOf(run(photoDrop, segments('photo-drop')))).toBe(
      '/app/dashboard',
    );
  });
});

describe('safeReturnUrl', () => {
  it('accepts paths inside the app only', () => {
    expect(safeReturnUrl('/app/files')).toBe('/app/files');
    expect(safeReturnUrl('//evil.example')).toBe('/app/dashboard');
    expect(safeReturnUrl('https://evil.example')).toBe('/app/dashboard');
    expect(safeReturnUrl(null)).toBe('/app/dashboard');
  });
});
