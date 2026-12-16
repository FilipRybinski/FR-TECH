import { TestBed } from '@angular/core/testing';
import {
  provideRouter,
  Router,
  type Route,
  type Routes,
} from '@angular/router';

import { appRoutes } from './app.routes';

/** Children of a route, the lazy ones loaded. */
async function childrenOf(route: Route): Promise<Routes> {
  if (route.children) {
    return route.children;
  }
  if (!route.loadChildren) {
    return [];
  }
  const loaded = await route.loadChildren();
  return Array.isArray(loaded) ? loaded : [];
}

/** Paths of routes that render something with no guard on them or a parent. */
async function unguarded(routes: Routes, guarded: boolean): Promise<string[]> {
  const found: string[] = [];
  for (const route of routes) {
    if (route.redirectTo !== undefined) {
      continue;
    }
    const isGuarded = guarded || (route.canMatch?.length ?? 0) > 0;
    const renders = route.component ?? route.loadComponent;
    if (renders && !isGuarded) {
      found.push(route.path ?? '(matcher)');
    }
    found.push(...(await unguarded(await childrenOf(route), isGuarded)));
  }
  return found;
}

describe('appRoutes', () => {
  it('declares who may open every route (publicGuard, guestGuard, authGuard, featureGuard)', async () => {
    expect(await unguarded(appRoutes, false)).toEqual([]);
  });
});

describe('appRoutes: unknown addresses', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter(appRoutes)] });
  });

  it('keeps an unknown address and matches the "Nie ma takiej strony" route', async () => {
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/nie-ma');
    expect(router.url).toBe('/nie-ma');
    const leaf = router.routerState.snapshot.root.firstChild?.routeConfig;
    expect(leaf?.path).toBe('**');
    expect(leaf?.title).toBe('titles.notFound');
  });

  it('sends the old confirmation link to the sign-up page, not to the 404 page', async () => {
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/confirm-email?token=x');
    expect(router.url.startsWith('/complete-sign-up')).toBe(true);
  });
});
