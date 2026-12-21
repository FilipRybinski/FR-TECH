import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRoute,
  convertToParamMap,
  provideRouter,
  Router,
} from '@angular/router';
import { TERMS_VERSION } from '@fr-tech/shared/util-models';
import {
  AuthApi,
  AuthStore,
  REMEMBERED_LOGIN_EMAIL,
} from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { LoginForm } from './login-form';

describe('LoginForm', () => {
  const googleAvailable = vi.fn(async () => false);
  const store = { login: vi.fn(), register: vi.fn() };

  beforeEach(() => {
    localStorage.removeItem(REMEMBERED_LOGIN_EMAIL);
    googleAvailable.mockResolvedValue(false);
    store.login.mockReset();
    store.register.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthApi, useValue: { googleAvailable } },
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  async function render() {
    const fixture = TestBed.createComponent(LoginForm);
    const loggedIn = vi.fn();
    fixture.componentInstance.loggedIn.subscribe(loggedIn);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const fill = (id: string, value: string) => {
      const input = el.querySelector<HTMLInputElement>(`#${id}`);
      if (input) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
    };
    const submit = async () => {
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    return { fixture, el, fill, submit, loggedIn };
  }

  it('opens the second step with the Google challenge and removes it from the address', async () => {
    TestBed.overrideProvider(ActivatedRoute, {
      useValue: {
        snapshot: {
          fragment: 'challenge=abc',
          queryParamMap: convertToParamMap({}),
        },
      },
    });
    const navigate = vi
      .spyOn(TestBed.inject(Router), 'navigate')
      .mockResolvedValue(true);
    const { el } = await render();
    expect(el.querySelector('app-sign-in-step')).not.toBeNull();
    expect(el.querySelector('#login-email')).toBeNull();
    expect(navigate).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ fragment: undefined, replaceUrl: true }),
    );
  });

  async function openGoogle() {
    googleAvailable.mockResolvedValue(true);
    const rendered = await render();
    await rendered.fixture.whenStable();
    rendered.el
      .querySelector<HTMLButtonElement>('[data-testid="method-google"]')
      ?.click();
    await rendered.fixture.whenStable();
    return rendered;
  }

  it('offers Google as the third method only when it is configured', async () => {
    const { el } = await render();
    expect(el.querySelector('[data-testid="method-password"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="method-code"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="method-google"]')).toBeNull();
  });

  it('switches methods with pressed buttons and a labelled group', async () => {
    const { el, fixture } = await openGoogle();
    expect(el.querySelector('[role="group"]')?.getAttribute('aria-label')).toBe(
      'Metoda logowania',
    );
    const pressed = () =>
      [...el.querySelectorAll('[role="group"] button')].map((button) =>
        button.getAttribute('aria-pressed'),
      );
    expect(pressed()).toEqual(['false', 'false', 'true']);
    el.querySelector<HTMLButtonElement>('[data-testid="method-code"]')?.click();
    await fixture.whenStable();
    expect(pressed()).toEqual(['false', 'true', 'false']);
    expect(el.querySelector('#code-email')).not.toBeNull();
    expect(el.querySelector('#login-password')).toBeNull();
  });

  it('keeps Google disabled until the terms are accepted, then starts OAuth with the consent', async () => {
    const { el, fixture } = await openGoogle();
    expect(el.querySelector('a[href^="/Identity/Google/Start"]')).toBeNull();
    const disabled = [...el.querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => b.disabled && b.textContent?.includes('Google'),
    );
    expect(disabled?.textContent).toContain('Kontynuuj z Google');

    el.querySelector<HTMLInputElement>('#google-login-terms')?.click();
    await fixture.whenStable();
    const link = el.querySelector<HTMLAnchorElement>(
      'a[href^="/Identity/Google/Start"]',
    );
    expect(link?.getAttribute('href')).toBe(
      `/Identity/Google/Start?acceptTerms=true&termsVersion=${TERMS_VERSION}`,
    );
    expect(link?.querySelector('img')?.getAttribute('src')).toBe(
      '/icons/google.svg',
    );
  });

  it('remembers only the address after a successful sign-in with the Zard checkbox', async () => {
    store.login.mockResolvedValue({});
    const first = await render();
    first.fill('login-email', 'remember@example.com');
    first.fill('login-password', 'secret-password');
    first.el.querySelector<HTMLInputElement>('#login-remember')?.click();
    await first.submit();
    expect(store.login).toHaveBeenCalledWith({
      email: 'remember@example.com',
      password: 'secret-password',
      rememberMe: true,
    });
    expect(localStorage.getItem(REMEMBERED_LOGIN_EMAIL)).toBe(
      'remember@example.com',
    );

    const second = await render();
    expect(
      second.el.querySelector<HTMLInputElement>('#login-email')?.value,
    ).toBe('remember@example.com');
    expect(
      second.el.querySelector<HTMLInputElement>('#login-password')?.value,
    ).toBe('');
    second.el.querySelector<HTMLInputElement>('#login-remember')?.click();
    second.fill('login-password', 'secret-password');
    await second.submit();
    expect(localStorage.getItem(REMEMBERED_LOGIN_EMAIL)).toBeNull();
  });

  it('shows field errors instead of sending an empty form', async () => {
    const { el, submit } = await render();
    await submit();
    expect(el.querySelector('#login-email-error')?.textContent).toBe(
      'Podaj adres e-mail.',
    );
    expect(el.querySelector('#login-password-error')?.textContent).toBe(
      'Podaj hasło.',
    );
    expect(
      el.querySelector('#login-email')?.getAttribute('aria-describedby'),
    ).toBe('login-email-error');
    expect(store.login).not.toHaveBeenCalled();
  });

  it('signs in and emits loggedIn', async () => {
    store.login.mockResolvedValue({});
    const { fill, submit, loggedIn } = await render();
    fill('login-email', ' ala@example.pl ');
    fill('login-password', 'haslo1234');
    await submit();
    expect(store.login).toHaveBeenCalledWith({
      email: 'ala@example.pl',
      password: 'haslo1234',
      rememberMe: false,
    });
    expect(loggedIn).toHaveBeenCalled();
  });

  it('shows the invalid credentials message from the backend', async () => {
    store.login.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'InvalidCredentials', reason: 'Invalid Credentials' },
      }),
    );
    const { el, fill, submit, loggedIn } = await render();
    fill('login-email', 'ala@example.pl');
    fill('login-password', 'zle');
    await submit();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(
      'Nieprawidłowy e-mail lub hasło.',
    );
    expect(loggedIn).not.toHaveBeenCalled();
  });

  it('locks the form after too many attempts (429)', async () => {
    store.login.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        headers: new HttpHeaders({ 'Retry-After': '300' }),
        error: { code: 'TOO_MANY_ATTEMPTS', reason: 'Zbyt wiele prób.' },
      }),
    );
    const { el, fill, submit, loggedIn } = await render();
    fill('login-email', 'ala@example.pl');
    fill('login-password', 'zle');
    await submit();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Zbyt wiele nieudanych prób logowania',
    );
    expect(
      el.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled,
    ).toBe(true);
    expect(loggedIn).not.toHaveBeenCalled();
  });

  it('shows and hides the password', async () => {
    const { fixture, el } = await render();
    const toggle = el.querySelector<HTMLButtonElement>(
      'button[aria-label="Pokaż hasło"]',
    );
    toggle?.click();
    await fixture.whenStable();
    expect(el.querySelector('#login-password')?.getAttribute('type')).toBe(
      'text',
    );
    expect(toggle?.getAttribute('aria-label')).toBe('Ukryj hasło');
  });

  it('after a refusal offers a new registration link to the typed address (state 34)', async () => {
    store.login.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'InvalidCredentials', reason: 'x' },
      }),
    );
    store.register.mockResolvedValue(undefined);
    const { fixture, el, fill, submit } = await render();
    fill('login-email', 'ala@example.pl');
    fill('login-password', 'haslo1234');
    await submit();
    // One neutral message: it does not tell whether the account exists.
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Nieprawidłowy e-mail lub hasło.',
    );

    [...el.querySelectorAll<HTMLButtonElement>('button')]
      .find((b) => b.textContent?.trim() === 'Wyślij link ponownie')
      ?.click();
    await fixture.whenStable();
    expect(store.register).toHaveBeenCalledWith({ email: 'ala@example.pl' });
    expect(el.querySelector('[role="status"]')?.textContent).toContain(
      'Sprawdź skrzynkę ala@example.pl',
    );
  });

  it('explains a blocked account with its end and reason', async () => {
    store.login.mockRejectedValue(
      new HttpErrorResponse({
        status: 403,
        error: {
          code: 'ACCOUNT_BLOCKED',
          reason: 'x',
          blockedUntil: '2026-12-20T12:00:00',
          blockReason: 'Spam w wiadomościach',
        },
      }),
    );
    const { el, fill, submit } = await render();
    fill('login-email', 'ala@example.pl');
    fill('login-password', 'haslo1234');
    await submit();
    const alert = el.querySelector('[role="alert"]')?.textContent ?? '';
    expect(alert).toContain(
      'Twoje konto jest zablokowane do 20.12.2026, 12:00.',
    );
    expect(alert).toContain('Powód: Spam w wiadomościach');
  });

  it('opens "forgot password" with the typed e-mail in the navigation state', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate');
    const { el, fill } = await render();
    fill('login-email', 'ala@example.pl ');
    [...el.querySelectorAll<HTMLButtonElement>('button')]
      .find((b) => b.textContent?.trim() === 'Nie pamiętasz hasła?')
      ?.click();
    expect(navigate).toHaveBeenCalledWith(['/forgot-password'], {
      state: { email: 'ala@example.pl' },
    });
  });

  it('leaves server errors to the global snackbar', async () => {
    store.login.mockRejectedValue(new HttpErrorResponse({ status: 503 }));
    const { el, fill, submit } = await render();
    fill('login-email', 'ala@example.pl');
    fill('login-password', 'haslo1234');
    await submit();
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });
});
