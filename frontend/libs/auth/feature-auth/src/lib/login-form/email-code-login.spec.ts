import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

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
      emailChange: vi.fn(),
    };
    const { componentInstance: c } = fixture;
    c.signedIn.subscribe(events.signedIn);
    c.step.subscribe(events.step);
    c.blocked.subscribe(events.blocked);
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

  it('starts with the address, the step count and the one-time code promise', async () => {
    const { text, el } = await render('ala@example.pl');
    expect(text()).toContain('Krok 1 z 2 · Adres e-mail');
    expect(text()).toContain('Na ten adres wyślemy jednorazowy kod logowania');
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

  it('has its own "Zapamiętaj mnie" box that is sent with the code', async () => {
    store.loginWithCode.mockResolvedValue({ kind: 'signedIn', identity: {} });
    store.requestSignInCode.mockResolvedValue(undefined);
    const { fixture, el, type, submit, events } = await render();
    const box = el.querySelector<HTMLInputElement>('#code-remember');
    expect(box).not.toBeNull();
    expect(el.textContent).toContain('Zapamiętaj mnie');
    box?.click();
    await fixture.whenStable();
    expect(fixture.componentInstance.rememberMe()).toBe(true);
    type('code-email', 'ala@example.pl');
    await submit();
    type('login-code', '123456');
    await submit();
    expect(store.loginWithCode).toHaveBeenCalledWith(
      expect.objectContaining({ rememberMe: true }),
    );
    expect(events.signedIn).toHaveBeenCalled();
  });

  it('sends the "Zapamiętaj mnie" value of the form', async () => {
    store.loginWithCode.mockResolvedValue({ kind: 'signedIn', identity: {} });
    const { type, submit, fixture } = await toCodeStep();
    fixture.componentRef.setInput('rememberMe', true);
    type('login-code', '123456');
    await submit();
    expect(store.loginWithCode).toHaveBeenCalledWith(
      expect.objectContaining({ rememberMe: true }),
    );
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
      acceptTerms: true,
      termsVersion: '2026-12-07',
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
    const limit = el.querySelector('#code-limit');
    expect(limit?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Za dużo prób. Spróbuj ponownie za 01:00.',
    );
    const send = el.querySelector<HTMLButtonElement>('button[type="submit"]');
    expect(send?.disabled).toBe(true);
    expect(send?.textContent).toContain('Wyślij kod · 01:00');
  });

  it('puts the focus on the address when the attempt limit takes step 2 away', async () => {
    store.loginWithCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        error: { code: 'TOO_MANY_ATTEMPTS' },
        headers: new HttpHeaders({ 'Retry-After': '60' }),
      }),
    );
    const { fixture, type, submit, el } = await toCodeStep();
    type('login-code', '184209');
    await submit();
    fixture.detectChanges();
    await fixture.whenStable();
    const email = el.querySelector<HTMLInputElement>('#code-email');
    expect(email).not.toBeNull();
    expect(document.activeElement).toBe(email);
    // The limit is part of what the focused field announces, not a role="alert" that changes every second.
    expect(email?.getAttribute('aria-describedby')).toContain('code-limit');
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.querySelector('#code-limit [role="timer"]')?.textContent).toBe(
      '01:00',
    );
  });

  it('keeps the countdown quiet and says the limit and the end of it once', async () => {
    store.loginWithCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        error: { code: 'TOO_MANY_ATTEMPTS' },
        headers: new HttpHeaders({ 'Retry-After': '5' }),
      }),
    );
    const { fixture, type, submit, el } = await toCodeStep();
    type('login-code', '184209');
    await submit();
    fixture.detectChanges();
    const status = () =>
      el
        .querySelector('[role="status"]')
        ?.textContent?.replace(/[\s\u200B]+/g, ' ')
        .trim();
    expect(el.querySelector('[role="status"]')?.getAttribute('aria-live')).toBe(
      'polite',
    );
    expect(status()).toBe('Limit osiągnięty. Spróbuj ponownie za chwilę.');
    // Seconds tick on a timer that is not live: the status text does not change meanwhile.
    for (let second = 0; second < 4; second++) {
      vi.advanceTimersByTime(1000);
      fixture.detectChanges();
      expect(status()).toBe('Limit osiągnięty. Spróbuj ponownie za chwilę.');
    }
    vi.advanceTimersByTime(1000);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(status()).toBe('Limit minął. Możesz spróbować ponownie.');
    expect(el.querySelector('#code-limit')).toBeNull();
  });

  it('limits only "send again" on step 2: the code that arrived can still be entered', async () => {
    const { fixture, type, submit, el, text, events } = await toCodeStep();
    vi.advanceTimersByTime(60_000);
    await fixture.whenStable();
    store.requestSignInCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        headers: new HttpHeaders({ 'Retry-After': '40' }),
      }),
    );
    [...el.querySelectorAll('button')]
      .find((button) => button.textContent?.includes('Wyślij kod ponownie'))
      ?.click();
    await fixture.whenStable();
    fixture.detectChanges();

    // Still on step 2, the limit is shown next to "send again" and "send again" is gone.
    expect(text()).toContain('Krok 2 z 2');
    expect(
      el
        .querySelector('#code-resend-limit')
        ?.textContent?.replace(/\s+/g, ' ')
        .trim(),
    ).toBe('Za dużo próśb o nowy kod. Spróbuj ponownie za 00:40.');
    expect(text()).not.toContain('Wyślij kod ponownie');
    // The pressed button is gone: the focus moves to the code field instead of the page.
    expect(document.activeElement).toBe(el.querySelector('#login-code'));
    expect(
      el
        .querySelector('[role="status"]')
        ?.textContent?.replace(/\u200B/g, '')
        .trim(),
    ).toBe('Limit osiągnięty. Spróbuj ponownie za chwilę.');

    // The code that already went out is accepted while the limit runs.
    store.loginWithCode.mockResolvedValue({ kind: 'signedIn', identity: {} });
    type('login-code', '184209');
    expect(
      el.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled,
    ).toBe(false);
    await submit();
    expect(store.loginWithCode).toHaveBeenCalledWith({
      email: 'ala@example.pl',
      code: '184209',
      rememberMe: false,
      acceptTerms: true,
      termsVersion: '2026-12-07',
    });
    expect(events.signedIn).toHaveBeenCalled();
  });

  it('says when "send again" is possible again', async () => {
    const { fixture, el } = await toCodeStep();
    vi.advanceTimersByTime(60_000);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(
      el
        .querySelector('[role="status"]')
        ?.textContent?.replace(/\u200B/g, '')
        .trim(),
    ).toBe('Możesz już wysłać kod ponownie.');
  });

  it.each([0, 60_000])(
    'keeps the address step quiet when leaving confirmation after %i ms',
    async (elapsed) => {
      const { fixture, el } = await toCodeStep();
      vi.advanceTimersByTime(elapsed);
      fixture.detectChanges();
      await fixture.whenStable();

      const changeAddress = [...el.querySelectorAll('button')].find((button) =>
        button.textContent?.includes('Zmień adres'),
      );
      changeAddress?.click();
      await fixture.whenStable();
      expect(el.querySelector('#code-email')).not.toBeNull();
      const status = el.querySelector('[role="status"]');
      expect(status?.textContent?.trim()).toBe('');

      vi.advanceTimersByTime(60_000 - elapsed);
      fixture.detectChanges();
      await fixture.whenStable();
      expect(status?.textContent?.trim()).toBe('');
    },
  );

  it('keeps the six digits and waits when the Gateway refuses the verification itself', async () => {
    store.loginWithCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        headers: new HttpHeaders({ 'Retry-After': '30' }),
      }),
    );
    const { fixture, type, submit, el, text } = await toCodeStep();
    type('login-code', '184209');
    await submit();
    fixture.detectChanges();
    expect(text()).toContain('Krok 2 z 2');
    expect(el.querySelector<HTMLInputElement>('#login-code')?.value).toBe(
      '184209',
    );
    expect(
      el
        .querySelector('#login-code-limit')
        ?.textContent?.replace(/\s+/g, ' ')
        .trim(),
    ).toBe('Za dużo prób. Spróbuj ponownie za 00:30.');
    expect(
      el.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled,
    ).toBe(true);
    vi.advanceTimersByTime(30_000);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(el.querySelector('#login-code-limit')).toBeNull();
    expect(
      el.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled,
    ).toBe(false);
  });

  it('shows the same limit when the Gateway refuses too many requests', async () => {
    store.requestSignInCode.mockRejectedValue(
      new HttpErrorResponse({
        status: 429,
        headers: new HttpHeaders({ 'Retry-After': '45' }),
      }),
    );
    const { type, submit, text, fixture } = await render();
    type('code-email', 'ala@example.pl');
    await submit();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(text()).toContain('Za dużo prób. Spróbuj ponownie za 00:45.');
    // The send button is disabled by the countdown: the focus stays in the form, on the address.
    expect(document.activeElement).toBe(
      fixture.nativeElement.querySelector('#code-email'),
    );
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

  it('"Zmień adres" and "Wróć" both go back to step 1 and focus the address', async () => {
    const { el, fixture, text } = await toCodeStep();
    const press = (label: string) =>
      [...el.querySelectorAll('button')]
        .find((b) => b.textContent?.includes(label))
        ?.click();
    for (const label of ['Zmień adres', 'Wróć do logowania']) {
      press(label);
      fixture.detectChanges();
      await fixture.whenStable();
      const email = el.querySelector<HTMLInputElement>('#code-email');
      expect(email).not.toBeNull();
      expect(text()).toContain('Krok 1 z 2');
      expect(document.activeElement).toBe(email);
      // Back to step 2 for the next round.
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
      fixture.detectChanges();
      expect(text()).toContain('Krok 2 z 2');
    }
  });
});
