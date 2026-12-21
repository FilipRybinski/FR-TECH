import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import {
  provideRouter,
  Router,
  withComponentInputBinding,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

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

  it('a1e: the password error comes before the requirements list and is part of the field description', async () => {
    const { el, fill, submit } = await open();
    await fill('password', 'hasloslowo');
    await fill('confirmPassword', 'hasloslowo');
    await submit();
    const error = el.querySelector('#reset-password-error');
    const rules = el.querySelector('#reset-password-rules');
    if (!error || !rules) throw new Error('error or rules list missing');
    expect(
      error.compareDocumentPosition(rules) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect(
      el
        .querySelector('#reset-password')
        ?.getAttribute('aria-describedby')
        ?.split(' '),
    ).toEqual(['reset-password-error', 'reset-password-rules']);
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
    expect(el.textContent).toContain('Hasło zmienione');
    // M1 a9: what the change did, in three lines.
    expect(el.textContent).toContain(
      'Wylogowaliśmy Cię ze wszystkich urządzeń.',
    );
    expect(el.textContent).toContain(
      'Zaufane przeglądarki trzeba potwierdzić ponownie.',
    );
    expect(el.textContent).toContain('To nie ja');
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
    expect(el.textContent).toContain('Ten link już nie działa');
  });

  describe('link check before the form', () => {
    it('checks the token without using it and then shows the form', async () => {
      const { el } = await open();
      expect(store.checkResetPassword).toHaveBeenCalledExactlyOnceWith('tok');
      expect(store.resetPassword).not.toHaveBeenCalled();
      expect(el.querySelector('#reset-password')).not.toBeNull();
    });

    it('offers a new link for a used or expired link, with no inline form', async () => {
      store.checkResetPassword.mockRejectedValue(
        new HttpErrorResponse({
          status: 400,
          error: { code: 'InvalidAccountLink' },
        }),
      );
      const { el } = await open();
      expect(el.querySelector('h1')?.textContent?.trim()).toBe(
        'Ten link już nie działa',
      );
      expect(el.querySelector('form')).toBeNull();
      expect(
        el.querySelector('a[href="/forgot-password"]')?.textContent?.trim(),
      ).toBe('Poproś o nowy link');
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
      expect(el.textContent).toContain('Hasło zmienione');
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
    expect(el.textContent).toContain('Ten link już nie działa');
  });
  describe('two-step account (KON-R02, mockups a1-a7)', () => {
    const required = () =>
      new HttpErrorResponse({
        status: 400,
        error: { code: 'TWO_FACTOR_REQUIRED' },
      });
    const wrongCode = () =>
      new HttpErrorResponse({
        status: 400,
        error: { code: 'INVALID_TWO_FACTOR_CODE' },
      });

    function typeCode(el: HTMLElement, value: string) {
      const input = el.querySelector<HTMLInputElement>('#reset-code');
      if (!input) throw new Error('no code field');
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
    const click = async (el: HTMLElement, testId: string) => {
      el.querySelector<HTMLButtonElement>(`[data-testid="${testId}"]`)?.click();
      await new Promise((resolve) => setTimeout(resolve));
    };

    /** The link check already says the account has a second step (a1). */
    async function openAtStepOne() {
      store.checkResetPassword.mockResolvedValue({ twoFactorRequired: true });
      const page = await open();
      await page.fill('password', 'haslo1234');
      await page.fill('confirmPassword', 'haslo1234');
      return page;
    }

    async function openAtStepTwo() {
      const page = await openAtStepOne();
      await page.submit();
      return page;
    }

    it('shows "Krok 1 z 2" and "Dalej" upfront, and sends nothing before the code (a1)', async () => {
      const { el, submitButton } = await openAtStepOne();
      expect(el.textContent).toContain('Krok 1 z 2');
      expect(el.textContent).toContain('poprosimy o kod');
      expect(submitButton()?.textContent).toContain('Dalej');
      expect(store.resetPassword).not.toHaveBeenCalled();
    });

    it('moves to "Krok 2 z 2" locally and sends the password with the code (a2)', async () => {
      const { el, submit, submitButton } = await openAtStepTwo();
      expect(store.resetPassword).not.toHaveBeenCalled();
      expect(el.textContent).toContain('Krok 2 z 2');
      expect(el.textContent).toContain('Wpisz kod z aplikacji');
      expect(el.textContent).toContain('link z e-maila zostaje ważny');
      expect(el.querySelector('#reset-password')).toBeNull();
      expect(submitButton()?.textContent).toContain('Zmień hasło');

      store.resetPassword.mockResolvedValueOnce(undefined);
      typeCode(el, '123456');
      await submit();
      expect(store.resetPassword).toHaveBeenCalledExactlyOnceWith({
        token: 'tok',
        password: 'haslo1234',
        code: '123456',
      });
      expect(el.textContent).toContain('Hasło zmienione');
    });

    it('still asks for the code when the check did not say so, after the backend does', async () => {
      store.resetPassword.mockRejectedValueOnce(required());
      const { el, fill, submit } = await open();
      expect(el.textContent).not.toContain('Krok 1 z 2');
      await fill('password', 'haslo1234');
      await fill('confirmPassword', 'haslo1234');
      await submit();
      expect(
        el.querySelector('[data-testid="reset-code-block"]'),
      ).not.toBeNull();
      expect(el.textContent).toContain('Krok 2 z 2');
    });

    it('does not ask for the code and shows no steps on a plain account (a1b)', async () => {
      store.resetPassword.mockResolvedValue(undefined);
      const { el, fill, submit, submitButton } = await open();
      expect(el.textContent).not.toContain('Krok');
      expect(submitButton()?.textContent).toContain('Zapisz nowe hasło');
      await fill('password', 'haslo1234');
      await fill('confirmPassword', 'haslo1234');
      await submit();
      expect(el.querySelector('[data-testid="reset-code-block"]')).toBeNull();
    });

    it('shows a wrong app code as an alert and under the field, and keeps the field (a4)', async () => {
      const { el, submit, submitButton } = await openAtStepTwo();
      store.resetPassword.mockRejectedValueOnce(wrongCode());
      typeCode(el, '111111');
      await submit();
      expect(el.textContent).toContain('Ten kod nie pasuje.');
      expect(el.textContent).toContain('Hasło nie zostało zmienione.');
      expect(el.textContent).toContain('Sprawdź kod i zegar w telefonie.');
      expect(el.querySelector<HTMLInputElement>('#reset-code')?.value).toBe(
        '111111',
      );
      expect(submitButton()?.textContent).toContain('Spróbuj ponownie');
      expect(el.textContent).not.toContain('link z e-maila zostaje ważny');
    });

    it('rejects a malformed app code on the page without a request (a6f for the app code)', async () => {
      const { el, submit } = await openAtStepTwo();
      typeCode(el, '12ab');
      await submit();
      expect(store.resetPassword).not.toHaveBeenCalled();
      expect(el.textContent).toContain('Kod z aplikacji ma 6 cyfr.');
    });

    it('switches to a recovery code and back (a5)', async () => {
      const { el } = await openAtStepTwo();
      await click(el, 'reset-toggle-recovery');
      expect(
        el.querySelector<HTMLInputElement>('#reset-code')?.placeholder,
      ).toBe('xxxx-xxxx');
      expect(el.textContent).toContain('Wpisz kod zapasowy');
      expect(el.textContent).toContain('Każdy działa tylko raz.');
      expect(el.textContent).toContain('Nie mam też kodów zapasowych');
      await click(el, 'reset-toggle-recovery');
      expect(el.textContent).toContain('Wpisz kod z aplikacji');
      expect(el.textContent).not.toContain('Nie mam też kodów zapasowych');
    });

    it('rejects a recovery code in a wrong format before any request (a6f)', async () => {
      const { el, submit } = await openAtStepTwo();
      await click(el, 'reset-toggle-recovery');
      typeCode(el, '7k3f-91');
      await submit();
      expect(store.resetPassword).not.toHaveBeenCalled();
      expect(el.textContent).toContain('Kod zapasowy ma format xxxx-xxxx.');
    });

    it('a4: shows how many attempts are left after a wrong code', async () => {
      const { el, submit } = await openAtStepTwo();
      store.resetPassword.mockRejectedValueOnce(
        new HttpErrorResponse({
          status: 400,
          error: { code: 'INVALID_TWO_FACTOR_CODE', attemptsLeft: 2 },
        }),
      );
      typeCode(el, '123456');
      await submit();
      expect(
        el.querySelector('[data-testid="reset-attempts"]')?.textContent,
      ).toContain('2');
    });

    it('says an unknown recovery code was not recognised and the password stays (a6)', async () => {
      const { el, submit } = await openAtStepTwo();
      await click(el, 'reset-toggle-recovery');
      store.resetPassword.mockRejectedValueOnce(wrongCode());
      typeCode(el, '7k3f-91qx');
      await submit();
      expect(store.resetPassword).toHaveBeenLastCalledWith({
        token: 'tok',
        password: 'haslo1234',
        code: '7k3f-91qx',
      });
      expect(el.textContent).toContain('Nie rozpoznajemy tego kodu.');
      expect(el.textContent).toContain('Wpisz inny kod zapasowy.');
      expect(el.textContent).toContain('Nie mam kodów zapasowych');
    });

    it('opens the way for "no phone and no codes" and returns from it (a8 entry)', async () => {
      const { el } = await openAtStepTwo();
      await click(el, 'reset-toggle-recovery');
      await click(el, 'reset-no-codes');
      expect(el.querySelector('#no-second-step-title')).not.toBeNull();
      expect(el.querySelector('#reset-code')).toBeNull();
    });

    it('shows a network failure with the retry and changes nothing (a2n)', async () => {
      const { el, submit, submitButton } = await openAtStepTwo();
      store.resetPassword.mockRejectedValueOnce(
        new HttpErrorResponse({ status: 0 }),
      );
      typeCode(el, '123456');
      await submit();
      expect(el.textContent).toContain('Nie udało się połączyć.');
      expect(el.textContent).toContain('Nic nie zostało zmienione.');
      expect(el.querySelector('#reset-code')).not.toBeNull();
      expect(submitButton()?.textContent).toContain('Spróbuj ponownie');
    });

    it('shows the checking state while the code is sent (a3)', async () => {
      const { el, submit, fill } = await openAtStepTwo();
      let finish: () => void = () => undefined;
      store.resetPassword.mockReturnValueOnce(
        new Promise<void>((resolve) => (finish = resolve)),
      );
      typeCode(el, '123456');
      const sending = submit();
      await new Promise((resolve) => setTimeout(resolve));
      expect(el.textContent).toContain('Sprawdzamy kod');
      expect(el.textContent).toContain('Zmieniamy hasło…');
      expect(el.textContent).toContain('dopiero po poprawnym kodzie');
      expect(el.querySelector<HTMLInputElement>('#reset-code')?.disabled).toBe(
        true,
      );
      finish();
      await sending;
      void fill;
    });

    it('locks with a server countdown, a disabled retry and a way back to sign-in (a7)', async () => {
      const { el, submit } = await openAtStepTwo();
      store.resetPassword.mockRejectedValueOnce(
        new HttpErrorResponse({
          status: 429,
          error: { code: 'TOO_MANY_ATTEMPTS' },
          headers: new HttpHeaders({ 'Retry-After': '292' }),
        }),
      );
      typeCode(el, '000000');
      await submit();
      expect(el.textContent).toContain('Za dużo prób');
      expect(el.textContent).toContain(
        'Po przerwie ten sam link znowu zadziała.',
      );
      expect(el.querySelector('[role="timer"]')?.textContent?.trim()).toBe(
        '4:52',
      );
      expect(
        el.querySelector('[role="timer"]')?.getAttribute('aria-label'),
      ).toBe('Pozostały czas blokady');
      const retry = [...el.querySelectorAll('button')].find((b) =>
        b.textContent?.includes('Spróbuj ponownie'),
      );
      expect(retry?.hasAttribute('disabled')).toBe(true);
      expect(el.querySelector('a[href="/login"]')).not.toBeNull();
      expect(el.querySelector('#reset-code')).toBeNull();
    });
  });
});
