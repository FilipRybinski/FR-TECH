import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { RegisterForm } from './register-form';

describe('RegisterForm', () => {
  const store = { register: vi.fn() };

  beforeEach(() => {
    store.register.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  async function render(termsChanged = false) {
    const fixture = TestBed.createComponent(RegisterForm);
    fixture.componentRef.setInput('termsChanged', termsChanged);
    const registered = vi.fn();
    fixture.componentInstance.registered.subscribe(registered);
    const switchToCode = vi.fn();
    fixture.componentInstance.switchToCode.subscribe(switchToCode);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const fill = (value: string) => {
      const input = el.querySelector<HTMLInputElement>('#register-email');
      if (input) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
    };
    const submit = async () => {
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    const errorOf = () =>
      el.querySelector('#register-email-error')?.textContent?.trim();
    return { el, fill, submit, errorOf, registered, switchToCode };
  }

  it('asks only for the address (no password, no consent box)', async () => {
    const { el } = await render();
    expect(el.querySelector('input[type="password"]')).toBeNull();
    expect(el.querySelector('z-checkbox')).toBeNull();
    expect(el.textContent).toContain('Krok 1 z 3');
  });

  it('validates the address before anything is sent', async () => {
    const { fill, submit, errorOf } = await render();
    fill('to-nie-adres');
    await submit();
    expect(errorOf()).toBe('Podaj poprawny adres e-mail.');
    expect(store.register).not.toHaveBeenCalled();
  });

  it('offers "Użyj kodu z e-maila" and hands over the typed address', async () => {
    const { el, fill, switchToCode } = await render();
    const link = el.querySelector<HTMLButtonElement>(
      '[data-testid="register-use-code"]',
    );
    expect(link?.textContent?.trim()).toBe('Użyj kodu z e-maila');
    fill(' ala@example.pl ');
    link?.click();
    expect(switchToCode).toHaveBeenCalledWith('ala@example.pl');
    expect(store.register).not.toHaveBeenCalled();
  });

  it('requests the link and emits the address', async () => {
    store.register.mockResolvedValue(undefined);
    const { fill, submit, registered } = await render();
    fill(' ala@example.pl ');
    await submit();
    expect(store.register).toHaveBeenCalledWith({ email: 'ala@example.pl' });
    expect(registered).toHaveBeenCalledWith('ala@example.pl');
  });

  it('shows the network limit (429) inline and does not go on', async () => {
    store.register.mockRejectedValue(new HttpErrorResponse({ status: 429 }));
    const { el, fill, submit, registered } = await render();
    fill('ala@example.pl');
    await submit();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(
      'Za dużo prób z tej sieci. Spróbuj ponownie później.',
    );
    expect(registered).not.toHaveBeenCalled();
  });

  it('leaves server errors to the global snackbar', async () => {
    store.register.mockRejectedValue(new HttpErrorResponse({ status: 500 }));
    const { el, fill, submit, registered } = await render();
    fill('ala@example.pl');
    await submit();
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(registered).not.toHaveBeenCalled();
  });

  it('shows the warning about the changed Terms only after the return', async () => {
    expect(
      (await render()).el.querySelector(
        '[data-testid="terms-changed-warning"]',
      ),
    ).toBeNull();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
    const { el } = await render(true);
    expect(
      el.querySelector('[data-testid="terms-changed-warning"]')?.textContent,
    ).toContain('Regulamin się zmienił');
  });
});
