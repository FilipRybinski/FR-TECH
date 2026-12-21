import { TestBed } from '@angular/core/testing';
import {
  provideRouter,
  Router,
  UrlSegment,
  withComponentInputBinding,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { authMatcher } from '../auth.routes';
import { AuthPage } from './auth-page';

/** The element of the routed component. */
function routeElement(harness: RouterTestingHarness): HTMLElement {
  const element = harness.routeNativeElement;
  if (!element) {
    throw new Error('no routed component');
  }
  return element;
}

describe('AuthPage', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [{ matcher: authMatcher, component: AuthPage }],
          withComponentInputBinding(),
        ),
        provideI18nTesting({ auth: authPl }),
        {
          provide: AuthStore,
          useValue: {
            login: vi.fn(),
            register: vi.fn(async () => undefined),
          },
        },
      ],
    });
  });

  const heading = (el: HTMLElement) =>
    el.querySelector('h2')?.textContent?.trim();

  it('shows the screen from the URL, without tabs', async () => {
    const harness = await RouterTestingHarness.create('/register');
    const el = routeElement(harness);
    expect(heading(el)).toBe('Utwórz konto');
    expect(el.querySelector('app-register-form')).not.toBeNull();
    expect(el.querySelector('[role="tablist"]')).toBeNull();
  });

  it('changes the URL with the create-account link, keeping the query', async () => {
    const harness = await RouterTestingHarness.create(
      '/login?returnUrl=%2Fapp%2Ffiles',
    );
    const el = routeElement(harness);
    expect(heading(el)).toBe('Zaloguj się');
    expect(el.querySelector('[role="tablist"]')).toBeNull();

    const create = [...el.querySelectorAll('button')].find(
      (button) => button.textContent?.trim() === 'Utwórz konto',
    );
    create?.click();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe(
      '/register?returnUrl=%2Fapp%2Ffiles',
    );
    expect(heading(el)).toBe('Utwórz konto');
  });

  it('opens the code tab with the address after "Użyj kodu z e-maila"', async () => {
    const harness = await RouterTestingHarness.create('/register');
    const el = routeElement(harness);
    const input = el.querySelector<HTMLInputElement>('#register-email');
    if (input) {
      input.value = 'ala@example.pl';
      input.dispatchEvent(new Event('input'));
    }
    el.querySelector<HTMLButtonElement>(
      '[data-testid="register-use-code"]',
    )?.click();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/login');
    expect(heading(el)).toBe('Zaloguj się');
    expect(
      el
        .querySelector('[data-testid="method-code"]')
        ?.getAttribute('aria-pressed'),
    ).toBe('true');
    expect(el.querySelector<HTMLInputElement>('#code-email')?.value).toBe(
      'ala@example.pl',
    );
  });
});

describe('AuthPage with ?method=', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [{ matcher: authMatcher, component: AuthPage }],
          withComponentInputBinding(),
        ),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: { register: vi.fn() } },
      ],
    });
  });

  it('b9: method=code opens the code tab, focuses its field and leaves the address', async () => {
    const harness = await RouterTestingHarness.create('/login?method=code');
    await harness.fixture.whenStable();
    const el = routeElement(harness);
    expect(
      el
        .querySelector('[data-testid="method-code"]')
        ?.getAttribute('aria-pressed'),
    ).toBe('true');
    const field = el.querySelector<HTMLInputElement>('#code-email');
    expect(field).not.toBeNull();
    expect(document.activeElement).toBe(field);
    expect(TestBed.inject(Router).url).toBe('/login');
  });

  it.each(['password', 'google'])(
    'method=%s keeps the password tab and the marker leaves the address',
    async (method) => {
      const harness = await RouterTestingHarness.create(
        `/login?method=${method}`,
      );
      await harness.fixture.whenStable();
      expect(
        routeElement(harness)
          .querySelector('[data-testid="method-password"]')
          ?.getAttribute('aria-pressed'),
      ).toBe('true');
      expect(TestBed.inject(Router).url).toBe('/login');
    },
  );
});

describe('AuthPage after registration', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [{ matcher: authMatcher, component: AuthPage }],
          withComponentInputBinding(),
        ),
        provideI18nTesting({ auth: authPl }),
        {
          provide: AuthStore,
          useValue: { register: vi.fn(async () => undefined) },
        },
      ],
    });
  });

  it('shows "Prośba przyjęta" instead of signing in', async () => {
    const harness = await RouterTestingHarness.create('/register');
    const el = routeElement(harness);
    const input = el.querySelector<HTMLInputElement>('#register-email');
    if (input) {
      input.value = 'ala@example.pl';
      input.dispatchEvent(new Event('input'));
    }
    el.querySelector('form')?.dispatchEvent(new Event('submit'));
    await harness.fixture.whenStable();

    const status = el.querySelector('[role="status"]');
    expect(el.querySelector('h2')?.textContent?.trim()).toBe('Prośba przyjęta');
    expect(status?.textContent).toContain(
      'Sprawdź skrzynkę ala@example.pl. W wiadomości znajdziesz dalsze instrukcje.',
    );
    expect(el.querySelector('aside')?.textContent).toContain(
      'Samo wysłanie prośby nie zmienia konta.',
    );
    expect(el.textContent).toContain('wyślij ponownie za');
    expect(el.querySelector('[role="tablist"]')).toBeNull();
  });
});

describe('AuthPage after the Terms changed', () => {
  it('shows the warning and removes the marker from the address', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [{ matcher: authMatcher, component: AuthPage }],
          withComponentInputBinding(),
        ),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: { register: vi.fn() } },
      ],
    });
    const harness = await RouterTestingHarness.create(
      '/register?terms=changed',
    );
    await harness.fixture.whenStable();
    const el = routeElement(harness);
    expect(
      el.querySelector('[data-testid="terms-changed-warning"]'),
    ).not.toBeNull();
    expect(TestBed.inject(Router).url).toBe('/register');
  });
});

describe('authMatcher', () => {
  it('matches only /login and /register', () => {
    const match = (...paths: string[]) =>
      authMatcher(paths.map((path) => new UrlSegment(path, {})));
    expect(match('login')?.posParams?.['mode']?.path).toBe('login');
    expect(match('register')).not.toBeNull();
    expect(match('logowanie')).toBeNull();
    expect(match('login', 'x')).toBeNull();
  });
});
