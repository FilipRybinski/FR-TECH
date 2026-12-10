import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthApi, AuthStore } from '@myapp/auth/data-access';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { LoginForm, REMEMBERED_LOGIN_EMAIL } from './login-form';

describe('LoginForm', () => {
  const googleAvailable = vi.fn(async () => false);
  const store = { login: vi.fn(), resendConfirmationEmail: vi.fn() };

  beforeEach(() => {
    localStorage.removeItem(REMEMBERED_LOGIN_EMAIL);
    googleAvailable.mockResolvedValue(false);
    store.login.mockReset();
    store.resendConfirmationEmail.mockReset();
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

  it('starts Google OAuth and only requests registration after terms are accepted', async () => {
    googleAvailable.mockResolvedValue(true);
    const { el, fixture } = await render();
    const link = el.querySelector<HTMLAnchorElement>(
      'a[href^="/Identity/Google/Start"]',
    );
    expect(link?.getAttribute('href')).toBe('/Identity/Google/Start');
    expect(link?.querySelector('img')?.getAttribute('src')).toBe(
      '/icons/google.svg',
    );

    const terms = el.querySelector<HTMLInputElement>('#google-login-terms');
    if (!terms)
      throw new Error('Google registration terms checkbox is missing');
    terms.click();
    await fixture.whenStable();
    expect(link?.getAttribute('href')).toBe(
      '/Identity/Google/Start?acceptTerms=true',
    );
  });

  it('does not leave for Google without the consent and says why', async () => {
    googleAvailable.mockResolvedValue(true);
    const { el, fixture } = await render();
    const link = el.querySelector<HTMLAnchorElement>(
      'a[href^="/Identity/Google/Start"]',
    );
    const click = new MouseEvent('click', { bubbles: true, cancelable: true });
    link?.dispatchEvent(click);
    await fixture.whenStable();
    expect(click.defaultPrevented).toBe(true);
    expect(
      el.querySelector('#google-login-terms-error')?.textContent,
    ).toContain('Zaznacz zgodę');

    el.querySelector<HTMLInputElement>('#google-login-terms')?.click();
    await fixture.whenStable();
    expect(el.querySelector('#google-login-terms-error')).toBeNull();
    const allowed = new MouseEvent('click', {
      bubbles: true,
      cancelable: true,
    });
    // jsdom would navigate on a real click; stop it after Angular's handler ran.
    link?.addEventListener('click', (event) => {
      expect(event.defaultPrevented).toBe(false);
      event.preventDefault();
    });
    link?.dispatchEvent(allowed);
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

  it('offers a new confirmation link for an unconfirmed e-mail', async () => {
    store.login.mockRejectedValue(
      new HttpErrorResponse({
        status: 403,
        error: { code: 'EmailNotConfirmed', reason: 'x' },
      }),
    );
    store.resendConfirmationEmail.mockResolvedValue(undefined);
    const { fixture, el, fill, submit } = await render();
    fill('login-email', 'ala@example.pl');
    fill('login-password', 'haslo1234');
    await submit();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Potwierdź adres e-mail, aby się zalogować.',
    );

    [...el.querySelectorAll<HTMLButtonElement>('button')]
      .find((b) => b.textContent?.trim() === 'Wyślij link ponownie')
      ?.click();
    await fixture.whenStable();
    expect(store.resendConfirmationEmail).toHaveBeenCalledWith(
      'ala@example.pl',
    );
    expect(el.querySelector('[role="status"]')?.textContent).toContain(
      'Sprawdź skrzynkę',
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
