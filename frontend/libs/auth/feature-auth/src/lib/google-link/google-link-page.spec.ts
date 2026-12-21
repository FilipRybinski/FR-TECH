import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import {
  AuthStore,
  GoogleLinkApi,
  type GoogleLink,
} from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { GoogleLinkPage } from './google-link-page';

describe('GoogleLinkPage', () => {
  const store = {
    requestSignInCode: vi.fn(),
    loginWithCode: vi.fn(),
    login: vi.fn(),
    completeTwoFactor: vi.fn(),
  };
  const api = { get: vi.fn(), confirm: vi.fn(), decline: vi.fn() };
  const ready: GoogleLink = {
    state: 'ready',
    email: 'anna@example.com',
    hasPassword: true,
  };
  const signedIn = { kind: 'signedIn', identity: {} };
  const twoFactor = {
    kind: 'step',
    step: { code: 'TWO_FACTOR_REQUIRED', challenge: 'ch1' },
  };
  const apiError = (code: string) =>
    new HttpErrorResponse({ status: 400, error: { code } });

  beforeEach(() => {
    for (const mock of [...Object.values(store), ...Object.values(api)]) {
      mock.mockReset();
    }
    api.get.mockResolvedValue(ready);
    api.confirm.mockResolvedValue(undefined);
    api.decline.mockResolvedValue(undefined);
    store.requestSignInCode.mockResolvedValue(undefined);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
        { provide: GoogleLinkApi, useValue: api },
      ],
    });
  });

  async function render() {
    const fixture = TestBed.createComponent(GoogleLinkPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const q = (id: string) =>
      el.querySelector<HTMLElement>(`[data-testid="${id}"]`);
    const click = async (id: string) => {
      q(id)?.click();
      await fixture.whenStable();
    };
    const type = async (id: string, value: string) => {
      const input = q(id);
      if (!(input instanceof HTMLInputElement)) throw new Error(id);
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await fixture.whenStable();
    };
    const submit = async () => {
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    return { el, q, click, type, submit };
  }

  it('b1: shows the account and both ways to sign in', async () => {
    const { el, q } = await render();
    expect(el.textContent).toContain('Ten adres ma już konto');
    expect(q('google-link-email')?.textContent).toBe('anna@example.com');
    expect(q('google-link-by-code')).not.toBeNull();
    expect(q('google-link-by-password')).not.toBeNull();
    expect(store.loginWithCode).not.toHaveBeenCalled();
  });

  it('hides the password way for an account without a password', async () => {
    api.get.mockResolvedValue({ ...ready, hasPassword: false });
    const { q } = await render();
    expect(q('google-link-by-password')).toBeNull();
  });

  it('b7 and b8: expired and unavailable requests', async () => {
    api.get.mockResolvedValue({
      state: 'expired',
      email: null,
      hasPassword: null,
    });
    const page = await render();
    expect(page.q('google-link-expired')).not.toBeNull();
    expect(page.q('google-link-restart')?.getAttribute('href')).toBe(
      '/Identity/Google/Start',
    );
  });

  it('b8: a request of another browser', async () => {
    api.get.mockResolvedValue({
      state: 'unavailable',
      email: null,
      hasPassword: null,
    });
    const { q } = await render();
    expect(q('google-link-unavailable')).not.toBeNull();
  });

  it('b2 to b4 to b5 to b6: e-mail code, no second step', async () => {
    store.loginWithCode.mockResolvedValue(signedIn);
    const { el, click, type, submit, q } = await render();
    await click('google-link-by-code');
    expect(store.requestSignInCode).toHaveBeenCalledWith('anna@example.com');
    expect(el.textContent).toContain('a***@example.com');
    expect(q('google-link-resend')?.hasAttribute('disabled')).toBe(true);
    await type('google-link-code', '204816');
    await submit();
    expect(store.loginWithCode).toHaveBeenCalledWith({
      email: 'anna@example.com',
      code: '204816',
      rememberMe: false,
      acceptTerms: false,
    });
    expect(api.confirm).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Połączyć konto Google?');
    await click('google-link-confirm');
    expect(api.confirm).toHaveBeenCalledTimes(1);
    expect(el.textContent).toContain('Google połączone');
    expect(el.textContent).toContain('a***@example.com');
    expect(q('google-link-settings')?.getAttribute('href')).toBe(
      '/app/settings/security',
    );
  });

  it('b2e: a wrong code connects nothing', async () => {
    store.loginWithCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'InvalidCredentials' },
      }),
    );
    const { el, click, type, submit, q } = await render();
    await click('google-link-by-code');
    await type('google-link-code', '111111');
    await submit();
    expect(q('google-link-wrong')).not.toBeNull();
    expect(el.textContent).toContain('Ten kod nie pasuje lub wygasł.');
    expect(el.textContent).toContain('Spróbuj ponownie albo wyślij nowy kod.');
    expect(api.confirm).not.toHaveBeenCalled();
  });

  it('refuses an incomplete code without asking the server', async () => {
    const { el, click, type, submit } = await render();
    await click('google-link-by-code');
    await type('google-link-code', '12');
    await submit();
    expect(store.loginWithCode).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Kod ma 6 cyfr.');
  });

  it('b2p: password, then the question', async () => {
    store.login.mockResolvedValue(signedIn);
    const { el, click, type, submit } = await render();
    await click('google-link-by-password');
    await type('google-link-password', 'Secret-1234');
    await submit();
    expect(store.login).toHaveBeenCalledWith({
      email: 'anna@example.com',
      password: 'Secret-1234',
      rememberMe: false,
    });
    expect(el.textContent).toContain('Połączyć konto Google?');
  });

  it('b3: an account with two steps asks the app code before the question', async () => {
    store.login.mockResolvedValue(twoFactor);
    store.completeTwoFactor.mockResolvedValue(signedIn);
    const { el, click, type, submit } = await render();
    await click('google-link-by-password');
    await type('google-link-password', 'Secret-1234');
    await submit();
    expect(el.textContent).toContain('Jeszcze weryfikacja dwuetapowa');
    expect(el.textContent).not.toContain('Połączyć konto Google?');
    expect(api.confirm).not.toHaveBeenCalled();
    await type('google-link-code', '731560');
    await submit();
    expect(store.completeTwoFactor).toHaveBeenCalledWith({
      challenge: 'ch1',
      code: '731560',
    });
    expect(el.textContent).toContain('Połączyć konto Google?');
  });

  it('b3e and b3b: a wrong app code, then a recovery code', async () => {
    store.login.mockResolvedValue(twoFactor);
    store.completeTwoFactor
      .mockRejectedValueOnce(apiError('InvalidCredentials'))
      .mockResolvedValueOnce(signedIn);
    const { el, click, type, submit } = await render();
    await click('google-link-by-password');
    await type('google-link-password', 'Secret-1234');
    await submit();
    await type('google-link-code', '111111');
    await submit();
    expect(el.textContent).toContain('Ten kod nie pasuje.');
    expect(el.textContent).toContain('Sprawdź kod i zegar w telefonie.');
    await click('google-link-recovery-toggle');
    expect(el.textContent).toContain('Wpisz kod zapasowy');
    await type('google-link-code', '7k3f-91qp');
    await submit();
    expect(store.completeTwoFactor).toHaveBeenLastCalledWith({
      challenge: 'ch1',
      recoveryCode: '7k3f-91qp',
    });
    expect(el.textContent).toContain('Połączyć konto Google?');
  });

  it('b4n: a failed connection changes nothing and can be repeated', async () => {
    store.loginWithCode.mockResolvedValue(signedIn);
    api.confirm
      .mockRejectedValueOnce(new HttpErrorResponse({ status: 0 }))
      .mockResolvedValueOnce(undefined);
    const { el, click, type, submit, q } = await render();
    await click('google-link-by-code');
    await type('google-link-code', '204816');
    await submit();
    await click('google-link-confirm');
    expect(q('google-link-failed')).not.toBeNull();
    expect(el.textContent).toContain('Nie udało się połączyć.');
    await click('google-link-confirm');
    expect(el.textContent).toContain('Google połączone');
  });

  it('a request that expired or was used meanwhile ends on b7 or b8', async () => {
    store.loginWithCode.mockResolvedValue(signedIn);
    api.confirm.mockRejectedValueOnce(apiError('GOOGLE_LINK_EXPIRED'));
    const { q, click, type, submit } = await render();
    await click('google-link-by-code');
    await type('google-link-code', '204816');
    await submit();
    await click('google-link-confirm');
    expect(q('google-link-expired')).not.toBeNull();
  });

  it('"Nie teraz" declines the request and leaves for the settings', async () => {
    store.loginWithCode.mockResolvedValue(signedIn);
    const navigate = vi
      .spyOn(TestBed.inject(Router), 'navigateByUrl')
      .mockResolvedValue(true);
    const { click, type, submit } = await render();
    await click('google-link-by-code');
    await type('google-link-code', '204816');
    await submit();
    await click('google-link-decline');
    expect(api.decline).toHaveBeenCalledTimes(1);
    expect(api.confirm).not.toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith('/app/settings/security');
  });
});
