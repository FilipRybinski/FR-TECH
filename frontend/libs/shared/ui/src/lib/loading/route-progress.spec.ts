import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import { ROUTE_PROGRESS_DELAY_MS, RouteProgress } from './route-progress';

@Component({ template: '' })
class Blank {}

describe('RouteProgress', () => {
  let release: () => void = () => undefined;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        provideI18nTesting(),
        provideRouter([
          { path: '', component: Blank },
          {
            path: 'slow',
            component: Blank,
            // A guard that waits, like a lazy chunk or the feature flags.
            canActivate: [
              () =>
                new Promise<boolean>(
                  (resolve) => (release = () => resolve(true)),
                ),
            ],
          },
          { path: 'fast', component: Blank },
        ]),
      ],
    });
  });

  afterEach(() => vi.useRealTimers());

  function bar(el: HTMLElement): HTMLElement | null {
    return el.querySelector('[role="progressbar"]');
  }

  it('shows the bar while a slow navigation waits and hides it after', async () => {
    const fixture = TestBed.createComponent(RouteProgress);
    const router = TestBed.inject(Router);
    const navigation = router.navigateByUrl('/slow');
    await vi.advanceTimersByTimeAsync(ROUTE_PROGRESS_DELAY_MS + 10);
    fixture.detectChanges();
    expect(bar(fixture.nativeElement)?.getAttribute('aria-label')).toBe(
      'Wczytywanie strony…',
    );

    release();
    await navigation;
    fixture.detectChanges();
    expect(bar(fixture.nativeElement)).toBeNull();
  });

  it('does not flash on a fast navigation', async () => {
    const fixture = TestBed.createComponent(RouteProgress);
    await TestBed.inject(Router).navigateByUrl('/fast');
    await vi.advanceTimersByTimeAsync(ROUTE_PROGRESS_DELAY_MS + 10);
    fixture.detectChanges();
    expect(bar(fixture.nativeElement)).toBeNull();
  });
});
