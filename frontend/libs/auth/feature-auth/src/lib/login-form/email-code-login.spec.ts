import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@myapp/auth/data-access';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { EmailCodeLogin } from './email-code-login';

describe('EmailCodeLogin', () => {
  const store = { requestSignInCode: vi.fn(), loginWithCode: vi.fn() };

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    store.requestSignInCode.mockReset();
    store.loginWithCode.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });
  afterEach(() => vi.useRealTimers());

  async function render(email = '') {
    const fixture = TestBed.createComponent(EmailCodeLogin);
    fixture.componentRef.setInput('email', email);
    const events = {
      signedIn: vi.fn(),
      step: vi.fn(),
      blocked: vi.fn(),
      back: vi.fn(),
      emailChange: vi.fn(),
    };
    const { componentInstance: c } = fixture;
    c.signedIn.subscribe(events.signedIn);
    c.step.subscribe(events.step);
    c.blocked.subscribe(events.blocked);
    c.back.subscribe(events.back);
    c.email.subscribe(events.emailChange);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const type = (id: string, value: string) => {
      const input = el.querySelector<HTMLInputElement>(`#${id}`);
      if (!input) throw new Error(`#${id} is missing`);
      input.value = value;
      input.dispatchEvent(new Event('input'));
    };
    const submit = async () => {
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    const text = () => el.textContent?.replace(/\s+/g, ' ').trim() ?? '';
    return { fixture, el, type, submit, text, events };
  }

  async function toCodeStep(email = 'ala@example.pl') {
    store.requestSignInCode.mockResolvedValue(undefined);
    const rendered = await render();
    rendered.type('code-email', email);
    await rendered.submit();
    return rendered;
  }

  it('starts with the address, the step count and the promise of six digits', async () => {
    const { text, el } = await render('ala@example.pl');
    expect(text()).toContain('Krok 1 z 2 · Adres e-mail');
    expect(text()).toContain('Wyślemy Ci sześciocyfrowy kod');
    expect(el.querySelector<HTMLInputElement>('#code-email')?.value).toBe(
      'ala@example.pl',
    );
  });

  it('validates the address before asking for a code', async () => {
    const { submit, text } = await render();
    await submit();
    expect(text()).toContain('Podaj adres e-mail.');
    expect(store.requestSignInCode).not.toHaveBeenCalled();
  });

  it('asks for the code, says "if the account exists" and starts the resend countdown', async () => {
    const { el, text, events } = await toCodeStep('  ala@example.pl ');
    expect(store.requestSignInCode).toHaveBeenCalledWith('ala@example.pl');
    expect(events.emailChange).toHaveBeenCalledWith('ala@example.pl');
    expect(text()).toContain('Krok 2 z 2 · Potwierdzenie');
    expect(text()).toContain(
      'Jeśli konto istnieje, kod trafi na adres ala@example.pl.',
    );
    expect(text()).toContain('Ponowna wysyłka za 01:00');
    const code = el.querySelector<HTMLInputElement>('#login-code');
    expect(code?.getAttribute('autocomplete')).toBe('one-time-code');
    expect(code?.getAttribute('inputmode')).toBe('numeric');
    expect(code?.hasAttribute('maxlength')).toBe(false);
  });

  it('counts down and then offers "Wyślij kod ponownie"', async () => {
    const { fixture, text, el } = await toCodeStep();
    vi.advanceTimersByTime(32_000);
    await fixture.whenStable();
    expect(text()).toContain('Ponowna wysyłka za 00:28');
    vi.advanceTimersByTime(28_000);
    await fixture.whenStable();
    const resend = [...el.querySelectorAll('button')].find((button) =>
      button.textContent?.includes('Wyślij kod ponownie'),
    );
    expect(resend).toBeDefined();
    resend?.click();
    await fixture.whenStable();
    expect(store.requestSignInCode).toHaveBeenCalledTimes(2);
    expect(text()).toContain('Ponowna wysyłka za 01:00');
  });

  it('keeps digits only, so a pasted "123 456" works', async () => {
    store.loginWithCode.mockResolvedValue({ kind: 'signedIn', identity: {} });
    const { type, submit, el, events } = await toCodeStep();
    type('login-code', '123 456');
    expect(el.querySelector<HTMLInputElement>('#login-code')?.value).toBe(
      '123456',
    );
    await submit();
    expect(store.loginWithCode).toHaveBeenCalledWith({
      email: 'ala@example.pl',
      code: '123456',
      rememberMe: false,
    });
    expect(events.signedIn).toHaveBeenCalled();
  });

  it('does not send an unfinished code', async () => {
    const { type, submit, text } = await toCodeStep();
    await submit();
    expect(text()).toContain('Wpisz kod z e-maila.');
    type('login-code', '123');
    await submit();
    expect(text()).toContain('Kod ma 6 cyfr.');
    expect(store.loginWithCode).not.toHaveBeenCalled();
  });

  it('marks a wrong code as invalid with an alert tied to the field', async () => {
    store.loginWithCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'INVALID_SIGN_IN_CODE' },
      }),
    );
    const { type, submit, el } = await toCodeStep();
    type('login-code', '184209');
    await submit();
    const input = el.querySelector('#login-code');
    expect(input?.getAttribute('aria-invalid')).toBe('true');
    expect(input?.getAttribute('aria-describedby')).toBe('login-code-error');
    const alert = el.querySelector('[role="alert"]');
    expect(alert?.id).toBe('login-code-error');
    expect(alert?.textContent).toContain('Kod jest błędny lub wygasł.');
  });

  it('hands a 2FA or reactivation step to the host', async () => {
    const step = { code: 'TWO_FACTOR_REQUIRED', challenge: 'c' };
    store.loginWithCode.mockResolvedValue({ kind: 'step', step });
    const { type, submit, events } = await toCodeStep();
    type('login-code', '184209');
    await submit();
    expect(events.step).toHaveBeenCalledWith(step);
    expect(events.signedIn).not.toHaveBeenCalled();
  });

  it('goes back to step 1 with a countdown after the attempt limit', async () => {
    store.loginWithCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        error: { code: 'TOO_MANY_ATTEMPTS' },
        headers: new HttpHeaders({ 'Retry-After': '60' }),
      }),
    );
    const { fixture, type, submit, el, text } = await toCodeStep();
    type('login-code', '184209');
    await submit();
    fixture.detectChanges();
    expect(text()).toContain('Krok 1 z 2');
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Za dużo prób. Spróbuj ponownie za 01:00.',
    );
    const send = el.querySelector<HTMLButtonElement>('button[type="submit"]');
    expect(send?.disabled).toBe(true);
    expect(send?.textContent).toContain('Wyślij kod · 01:00');
  });

  it('shows the same limit when the Gateway refuses too many requests', async () => {
    store.requestSignInCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        headers: new HttpHeaders({ 'Retry-After': '45' }),
      }),
    );
    const { type, submit, text } = await render();
    type('code-email', 'ala@example.pl');
    await submit();
    expect(text()).toContain('Za dużo prób. Spróbuj ponownie za 00:45.');
  });

  it('tells the host about a block that appeared after the code was sent', async () => {
    store.loginWithCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 403,
        error: { code: 'ACCOUNT_BLOCKED', blockedUntil: null },
      }),
    );
    const { type, submit, events } = await toCodeStep();
    type('login-code', '184209');
    await submit();
    expect(events.blocked).toHaveBeenCalledWith({ until: null, reason: null });
  });

  it('changes the address and leaves for the password tab', async () => {
    const { el, fixture, events } = await toCodeStep();
    const buttons = () => [...el.querySelectorAll('button')];
    buttons()
      .find((b) => b.textContent?.includes('Zmień adres'))
      ?.click();
    await fixture.whenStable();
    expect(el.querySelector('#code-email')).not.toBeNull();

    await (async () => {
      el.querySelector<HTMLInputElement>('#code-email')?.dispatchEvent(
        new Event('input'),
      );
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    })();
    buttons()
      .find((b) => b.textContent?.includes('Wróć do logowania'))
      ?.click();
    expect(events.back).toHaveBeenCalled();
  });
});
