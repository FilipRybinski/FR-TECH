import {
  HttpClient,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Events } from '@ngrx/signals/events';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';
import { firstValueFrom } from 'rxjs';

import { authEvents } from './auth-events';
import { authQueryKeys } from './auth-queries';
import { AuthStore } from './auth-store';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { credentialsInterceptor } from './credentials.interceptor';
import {
  readRememberedLoginEmail,
  REMEMBERED_LOGIN_EMAIL,
  writeRememberedLoginEmail,
} from './remembered-login';
import type { IdentityDto } from '@fr-tech/shared/util-api-contracts/identity/types';

const user: IdentityDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'ala@example.pl',
  preferences: {
    theme: 'light',
    language: 'pl',
    emailNotifications: false,
    textScale: 'md',
  },
  role: 'User',
  deniedModules: [],
  googleLinked: false,
  hasPassword: true,
  twoFactorEnabled: false,
  isNewAccount: false,
};

const twoFactorStep = {
  code: 'TWO_FACTOR_REQUIRED',
  challenge: 'c1',
  reactivation: null,
  deletionAt: null,
};

describe('AuthStore', () => {
  let store: AuthStore;
  let http: HttpTestingController;
  let queryClient: QueryClient;

  beforeEach(() => {
    queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([credentialsInterceptor])),
        provideHttpClientTesting(),
        provideTanStackQuery(() => queryClient),
        provideI18nTesting(),
      ],
    });
    store = TestBed.inject(AuthStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Answers the (deduplicated) IsAuthorized request(s). */
  function answerSession(
    body: IdentityDto | null,
    init?: { status: number; statusText: string },
  ) {
    const requests = http.match('/Identity/IsAuthorized');
    expect(requests.length).toBeGreaterThan(0);
    for (const request of requests) {
      expect(request.request.withCredentials).toBe(true);
      request.flush(body, init);
    }
  }

  async function signedOut() {
    const done = store.restoreSession();
    answerSession(null);
    await done;
  }

  it('restores a session and sends the cookie', async () => {
    const done = store.restoreSession();
    answerSession(user);
    await done;
    expect(store.user()).toEqual(user);
    expect(store.isAuthenticated()).toBe(true);
    expect(store.status()).toBe('authenticated');
  });

  it('asks the backend only once: the session is cached', async () => {
    const done = store.restoreSession();
    answerSession(user);
    await done;
    await store.restoreSession();
    http.expectNone('/Identity/IsAuthorized');
    expect(queryClient.getQueryData(authQueryKeys.session())).toEqual(user);
  });

  it('treats an empty IsAuthorized response as signed out', async () => {
    await signedOut();
    expect(store.status()).toBe('anonymous');
  });

  it('treats a failed or malformed IsAuthorized response as signed out', async () => {
    const done = store.restoreSession();
    answerSession(null, { status: 500, statusText: 'Error' });
    await done;
    expect(store.status()).toBe('anonymous');
  });

  it('logs in, caches the user and dispatches signedIn', async () => {
    await signedOut();
    const events: string[] = [];
    TestBed.inject(Events)
      .on(authEvents.signedIn)
      .subscribe((event) => events.push(event.payload.email));

    const done = store.login({
      email: user.email,
      password: 'haslo1234',
      rememberMe: false,
    });
    const req = http.expectOne('/Identity/SignIn');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({
      email: user.email,
      password: 'haslo1234',
      rememberMe: false,
    });
    req.flush(user);
    await expect(done).resolves.toEqual({ kind: 'signedIn', identity: user });
    expect(store.isAuthenticated()).toBe(true);
    expect(events).toEqual([user.email]);
  });

  it('returns the 2FA step without starting a session', async () => {
    await signedOut();
    const done = store.login({
      email: user.email,
      password: 'haslo1234',
      rememberMe: false,
    });
    http.expectOne('/Identity/SignIn').flush(twoFactorStep);
    await expect(done).resolves.toEqual({ kind: 'step', step: twoFactorStep });
    expect(store.isAuthenticated()).toBe(false);
  });

  it('finishes the sign-in with the code of the app', async () => {
    await signedOut();
    const done = store.completeTwoFactor({ challenge: 'c1', code: '123456' });
    const req = http.expectOne('/Identity/SignIn/TwoFactor');
    expect(req.request.body).toEqual({ challenge: 'c1', code: '123456' });
    req.flush(user);
    await done;
    expect(store.isAuthenticated()).toBe(true);
  });

  it('asks for a sign-in code by e-mail without signing in', async () => {
    await signedOut();
    const done = store.requestSignInCode(user.email);
    const req = http.expectOne('/Identity/SignIn/Code/Request');
    expect(req.request.body).toEqual({ email: user.email });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await done;
    expect(store.isAuthenticated()).toBe(false);
  });

  it('signs in with the code from the e-mail and caches the user', async () => {
    await signedOut();
    const done = store.loginWithCode({
      email: user.email,
      code: '184209',
      rememberMe: false,
      acceptTerms: true,
      termsVersion: '2026-12-07',
    });
    const req = http.expectOne('/Identity/SignIn/Code');
    expect(req.request.body).toEqual({
      email: user.email,
      code: '184209',
      rememberMe: false,
      acceptTerms: true,
      termsVersion: '2026-12-07',
      language: 'pl',
    });
    req.flush(user);
    await expect(done).resolves.toEqual({ kind: 'signedIn', identity: user });
    expect(store.isAuthenticated()).toBe(true);
  });

  it('returns the next step after a right code when 2FA is on', async () => {
    await signedOut();
    const done = store.loginWithCode({
      email: user.email,
      code: '184209',
      rememberMe: false,
      acceptTerms: true,
      termsVersion: '2026-12-07',
    });
    http.expectOne('/Identity/SignIn/Code').flush(twoFactorStep);
    await expect(done).resolves.toEqual({ kind: 'step', step: twoFactorStep });
    expect(store.isAuthenticated()).toBe(false);
  });

  it('reactivates a deactivated account and signs in', async () => {
    await signedOut();
    const done = store.reactivate('r1');
    const req = http.expectOne('/Identity/ReactivateAccount');
    expect(req.request.body).toEqual({ reactivation: 'r1' });
    req.flush(user);
    await expect(done).resolves.toEqual(user);
    expect(store.isAuthenticated()).toBe(true);
  });

  it('rejects a response that does not match the contract', async () => {
    await signedOut();
    const done = store.login({
      email: user.email,
      password: 'haslo1234',
      rememberMe: false,
    });
    http.expectOne('/Identity/SignIn').flush({ id: '' });
    await expect(done).rejects.toThrow();
    expect(store.isAuthenticated()).toBe(false);
  });

  it('rethrows a failed login and stays signed out', async () => {
    await signedOut();
    const done = store.login({
      email: user.email,
      password: 'zle',
      rememberMe: false,
    });
    http
      .expectOne('/Identity/SignIn')
      .flush(
        { code: 'InvalidCredentials', reason: 'Invalid Credentials' },
        { status: 400, statusText: 'Bad Request' },
      );
    await expect(done).rejects.toMatchObject({ status: 400 });
    expect(store.isAuthenticated()).toBe(false);
  });

  it('requests a registration link: only the address and the language, 204, no session', async () => {
    await signedOut();
    const done = store.register({ email: user.email });
    const req = http.expectOne('/Identity/SignUp');
    expect(req.request.body).toEqual({ email: user.email, language: 'pl' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await expect(done).resolves.toBeUndefined();
    expect(store.isAuthenticated()).toBe(false);
  });

  it('completes the registration with the token, password and the Terms version', async () => {
    await signedOut();
    const request = {
      token: 't',
      password: 'haslo1234',
      acceptTerms: true,
      termsVersion: '2026-12-07',
    };
    const done = store.completeSignUp(request);
    const req = http.expectOne('/Identity/SignUp/Complete');
    expect(req.request.body).toEqual({ ...request, language: 'pl' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await expect(done).resolves.toBeUndefined();
    expect(store.isAuthenticated()).toBe(false);
  });

  it('forgets the remembered address and "Zapamiętaj mnie" on logout, even when it fails', async () => {
    writeRememberedLoginEmail('anna@example.pl');
    expect(readRememberedLoginEmail()).toBe('anna@example.pl');

    const done = store.logout();
    http
      .expectOne({ method: 'POST', url: '/Identity/Logout' })
      .flush(null, { status: 500, statusText: 'Server Error' });
    await done;

    expect(readRememberedLoginEmail()).toBe('');
    expect(localStorage.getItem(REMEMBERED_LOGIN_EMAIL)).toBeNull();
  });

  it('clears the user and cached data on logout, even when it fails', async () => {
    const restore = store.restoreSession();
    answerSession(user);
    await restore;
    queryClient.setQueryData(['projects'], ['secret']);
    let signedOutEvents = 0;
    TestBed.inject(Events)
      .on(authEvents.signedOut)
      .subscribe(() => signedOutEvents++);

    const done = store.logout();
    http
      .expectOne({ method: 'POST', url: '/Identity/Logout' })
      .flush(null, { status: 401, statusText: 'Unauthorized' });
    await done;
    expect(store.user()).toBeNull();
    expect(store.status()).toBe('anonymous');
    expect(queryClient.getQueryData(['projects'])).toBeUndefined();
    expect(signedOutEvents).toBe(1);
  });

  type LinkMethod = 'forgotPassword';
  const linkCases: [LinkMethod, string, string, Record<string, string>][] = [
    [
      'forgotPassword',
      'a@b.pl',
      '/Identity/ForgotPassword',
      { email: 'a@b.pl' },
    ],
  ];

  it.each(linkCases)('%s posts to %s', async (method, arg, url, body) => {
    const done = store[method](arg);
    const req = http.expectOne(url);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(body);
    expect(req.request.withCredentials).toBe(true);
    req.flush(null, { status: 204, statusText: 'No Content' });
    await expect(done).resolves.toBeUndefined();
  });

  it('resets the password with the token from the link', async () => {
    const done = store.resetPassword({ token: 't', password: 'haslo1234' });
    const req = http.expectOne('/Identity/ResetPassword');
    expect(req.request.body).toEqual({ token: 't', password: 'haslo1234' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await done;
  });

  it('checks a reset link through the read-only endpoint', async () => {
    const done = store.checkResetPassword('t');
    const req = http.expectOne('/Identity/ResetPassword/Check');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ token: 't' });
    req.flush({ twoFactorRequired: true });
    await expect(done).resolves.toEqual({ twoFactorRequired: true });
  });

  it('asks upfront how this browser is trusted before a two-factor switch-off', async () => {
    const done = store.checkTwoFactorDisable('t');
    const req = http.expectOne('/Identity/TwoFactor/DisableRequest/Check');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ token: 't' });
    req.flush({
      state: 'ask',
      trustedBrowser: true,
      passwordRequired: true,
      pending: null,
      maskedEmail: null,
    });
    await expect(done).resolves.toMatchObject({
      state: 'ask',
      trustedBrowser: true,
      passwordRequired: true,
    });
  });

  it('cancels a switch-off request through the link of its mail', async () => {
    const done = store.cancelTwoFactorDisableByLink('t');
    const req = http.expectOne('/Identity/TwoFactor/DisableRequest/Cancel');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ token: 't' });
    req.flush({
      state: 'cancelled',
      trustedBrowser: true,
      passwordRequired: true,
      pending: null,
      maskedEmail: 'a***@example.com',
    });
    await expect(done).resolves.toMatchObject({ state: 'cancelled' });
  });

  it('reads the configured administrator address, null when empty', async () => {
    const done = store.adminContact();
    http.expectOne('/Identity/Contact/Admin').flush({ email: '' });
    await expect(done).resolves.toBeNull();
    const second = store.adminContact();
    http
      .expectOne('/Identity/Contact/Admin')
      .flush({ email: 'a@example.test' });
    await expect(second).resolves.toBe('a@example.test');
  });

  it('sends the cookie to the other gateway services too', async () => {
    const client = TestBed.inject(HttpClient);
    const done = firstValueFrom(client.get('/Notification/unread-count'));
    const req = http.expectOne('/Notification/unread-count');
    expect(req.request.withCredentials).toBe(true);
    req.flush({ count: 0 });
    await done;
  });
});
