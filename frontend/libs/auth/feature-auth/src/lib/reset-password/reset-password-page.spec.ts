import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import {
  provideRouter,
  Router,
  withComponentInputBinding,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthStore } from '@myapp/auth/data-access';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { ResetPasswordPage } from './reset-password-page';

describe('ResetPasswordPage', () => {
  const store = { resetPassword: vi.fn(), checkResetPassword: vi.fn() };

  beforeEach(() => {
    store.resetPassword.mockReset();
    store.checkResetPassword.mockReset();
    store.checkResetPassword.mockResolvedValue(undefined);
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [{ path: 'reset-password', component: ResetPasswordPage }],
          withComponentInputBinding(),
        ),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  async function open(url = '/reset-password?token=tok') {
    const harness = await RouterTestingHarness.create(url);
    // The link check answers in a microtask; the form shows after it.
    await harness.fixture.whenStable();
    await Promise.resolve();
    harness.detectChanges();
    const el = harness.routeNativeElement ?? document.createElement('div');
    const fill = async (id: string, value: string) => {
      const input = el.querySelector<HTMLInputElement>(`#reset-${id}`);
      if (input) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
      await harness.fixture.whenStable();
    };
    const submitButton = () =>
      el.querySelector<HTMLButtonElement>('button[type="submit"]');
    const submit = async () => {
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await harness.fixture.whenStable();
    };
    return { el, fill, submit, submitButton };
  }

  it('checks the requirements live and blocks saving until they are met', async () => {
    const { el, fill, submitButton } = await open();
    expect(submitButton()?.disabled).toBe(true);
    await fill('password', 'krotkie');
    expect(el.textContent).toContain('(niespełnione)');
    await fill('password', 'haslo1234');
    expect(el.textContent).not.toContain('(niespełnione)');
    await fill('confirmPassword', 'inne');
    expect(el.textContent).toContain('Hasła nie są takie same.');
    expect(submitButton()?.disabled).toBe(true);
    await fill('confirmPassword', 'haslo1234');
    expect(submitButton()?.disabled).toBe(false);
  });

  it('saves the new password with the token', async () => {
    store.resetPassword.mockResolvedValue(undefined);
    const { el, fill, submit } = await open();
    await fill('password', 'haslo1234');
    await fill('confirmPassword', 'haslo1234');
    await submit();
    expect(store.resetPassword).toHaveBeenCalledWith({
      token: 'tok',
      password: 'haslo1234',
    });
    expect(el.textContent).toContain('Hasło zostało zmienione');
    expect(el.querySelector('a[href="/login"]')).not.toBeNull();
  });

  it('shows "Link wygasł" when the link is used up', async () => {
    store.resetPassword.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'InvalidAccountLink' },
      }),
    );
    const { el, fill, submit } = await open();
    await fill('password', 'haslo1234');
    await fill('confirmPassword', 'haslo1234');
    await submit();
    expect(el.textContent).toContain('Link do resetu hasła wygasł');
  });

  describe('link check before the form', () => {
    it('checks the token without using it and then shows the form', async () => {
      const { el } = await open();
      expect(store.checkResetPassword).toHaveBeenCalledExactlyOnceWith('tok');
      expect(store.resetPassword).not.toHaveBeenCalled();
      expect(el.querySelector('#reset-password')).not.toBeNull();
    });

    it('shows "Link wygasł" upfront for a used or expired link, with no form', async () => {
      store.checkResetPassword.mockRejectedValue(
        new HttpErrorResponse({
          status: 400,
          error: { code: 'InvalidAccountLink' },
        }),
      );
      const { el } = await open();
      expect(el.textContent).toContain('Link do resetu hasła wygasł');
      expect(el.querySelector('#reset-password')).toBeNull();
    });

    it('shows the form when the check itself fails (the save decides)', async () => {
      store.checkResetPassword.mockRejectedValue(
        new HttpErrorResponse({ status: 503, headers: new HttpHeaders() }),
      );
      const { el } = await open();
      expect(el.querySelector('#reset-password')).not.toBeNull();
    });

    it('does not call the backend without a token', async () => {
      await open('/reset-password');
      expect(store.checkResetPassword).not.toHaveBeenCalled();
    });
  });

  describe('token in the address', () => {
    afterEach(() => history.replaceState(null, '', '/'));

    it('reads #token= and removes it from the address at once', async () => {
      store.resetPassword.mockResolvedValue(undefined);
      history.replaceState(null, '', '/reset-password#token=frag');
      const { el, fill, submit } = await open('/reset-password');
      expect(location.hash).toBe('');
      expect(location.href).not.toContain('frag');
      await fill('password', 'haslo1234');
      await fill('confirmPassword', 'haslo1234');
      await submit();
      expect(store.resetPassword).toHaveBeenCalledWith({
        token: 'frag',
        password: 'haslo1234',
      });
      expect(el.textContent).toContain('Hasło zostało zmienione');
    });

    it('still accepts an older ?token= link and cleans the address', async () => {
      const harness = await RouterTestingHarness.create(
        '/reset-password?token=old',
      );
      await harness.fixture.whenStable();
      expect(TestBed.inject(Router).url).toBe('/reset-password');
    });
  });

  it('shows "Link wygasł" at once without a token', async () => {
    const { el } = await open('/reset-password');
    expect(el.textContent).toContain('Link do resetu hasła wygasł');
  });
  describe('two-step account (KON-R02)', () => {
    const required = () =>
      new HttpErrorResponse({
        status: 400,
        error: { code: 'TWO_FACTOR_REQUIRED' },
      });

    function typeCode(el: HTMLElement, value: string) {
      const input = el.querySelector<HTMLInputElement>('#reset-code');
      if (!input) throw new Error('no code field');
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }

    async function askForCode() {
      store.resetPassword.mockRejectedValueOnce(required());
      const page = await open();
      await page.fill('password', 'haslo1234');
      await page.fill('confirmPassword', 'haslo1234');
      await page.submit();
      return page;
    }

    it('asks for the code when the backend says it is needed, and sends it with the password', async () => {
      const { el, submit, submitButton } = await askForCode();
      expect(
        el.querySelector('[data-testid="reset-code-block"]'),
      ).not.toBeNull();
      expect(submitButton()?.disabled).toBe(true);

      store.resetPassword.mockResolvedValueOnce(undefined);
      typeCode(el, '123456');
      await submit();
      expect(store.resetPassword).toHaveBeenLastCalledWith({
        token: 'tok',
        password: 'haslo1234',
        code: '123456',
      });
      expect(el.textContent).toContain('Hasło zostało zmienione');
    });

    it('does not ask for the code on a plain account', async () => {
      store.resetPassword.mockResolvedValue(undefined);
      const { el, fill, submit } = await open();
      await fill('password', 'haslo1234');
      await fill('confirmPassword', 'haslo1234');
      await submit();
      expect(el.querySelector('[data-testid="reset-code-block"]')).toBeNull();
    });

    it('shows a wrong code next to the field and keeps the form', async () => {
      const { el, submit } = await askForCode();
      store.resetPassword.mockRejectedValueOnce(
        new HttpErrorResponse({
          status: 400,
          error: { code: 'INVALID_TWO_FACTOR_CODE' },
        }),
      );
      typeCode(el, '000000');
      await submit();
      expect(el.textContent).toContain('Nieprawidłowy kod');
      expect(el.querySelector('#reset-code')).not.toBeNull();
    });

    it('switches to a recovery code', async () => {
      const { el } = await askForCode();
      el.querySelector<HTMLButtonElement>(
        '[data-testid="reset-code-block"] button',
      )?.click();
      await new Promise((resolve) => setTimeout(resolve));
      expect(
        el.querySelector<HTMLInputElement>('#reset-code')?.placeholder,
      ).toBe('xxxx-xxxx');
    });

    it('locks the form with a countdown after too many attempts', async () => {
      const { el, submit, submitButton } = await askForCode();
      store.resetPassword.mockRejectedValueOnce(
        new HttpErrorResponse({
          status: 429,
          error: { code: 'TOO_MANY_ATTEMPTS' },
          headers: new HttpHeaders({ 'Retry-After': '120' }),
        }),
      );
      typeCode(el, '000000');
      await submit();
      expect(el.textContent).toContain('Zbyt wiele nieudanych prób');
      expect(submitButton()?.disabled).toBe(true);
    });
  });
});
