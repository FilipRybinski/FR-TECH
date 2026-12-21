import type { SignInStepDto } from '@fr-tech/shared/util-api-contracts/identity/types';
import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { SignInStepPanel } from './sign-in-step';

describe('SignInStepPanel', () => {
  const store = { completeTwoFactor: vi.fn(), reactivate: vi.fn() };

  beforeEach(() => {
    store.completeTwoFactor.mockReset();
    store.reactivate.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  async function render(step: SignInStepDto) {
    const fixture = TestBed.createComponent(SignInStepPanel);
    fixture.componentRef.setInput('step', step);
    const signedIn = vi.fn();
    fixture.componentInstance.signedIn.subscribe(signedIn);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const type = async (value: string) => {
      const input = el.querySelector<HTMLInputElement>('#two-factor-code');
      if (!input) throw new Error('code field is missing');
      input.value = value;
      input.dispatchEvent(new Event('input'));
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    return { fixture, el, type, signedIn };
  }

  const twoFactor: SignInStepDto = {
    code: 'TWO_FACTOR_REQUIRED',
    challenge: 'c1',
    reactivation: null,
    deletionAt: null,
  };

  it('sends the app code without spaces and signs in', async () => {
    store.completeTwoFactor.mockResolvedValue({ kind: 'signedIn' });
    const { type, signedIn, el } = await render(twoFactor);
    expect(el.textContent).toContain('Weryfikacja dwuetapowa');

    await type('123 456');

    expect(store.completeTwoFactor).toHaveBeenCalledWith({
      challenge: 'c1',
      code: '123456',
    });
    expect(signedIn).toHaveBeenCalled();
  });

  it('checks the format before sending', async () => {
    const { type, el } = await render(twoFactor);
    await type('12345');
    expect(store.completeTwoFactor).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Kod ma 6 cyfr.');
  });

  it('switches to a recovery code', async () => {
    store.completeTwoFactor.mockResolvedValue({ kind: 'signedIn' });
    const { fixture, el, type } = await render(twoFactor);
    const toggle = [...el.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Użyj kodu zapasowego'),
    );
    toggle?.click();
    await fixture.whenStable();

    await type('abcd-1234');

    expect(store.completeTwoFactor).toHaveBeenCalledWith({
      challenge: 'c1',
      recoveryCode: 'abcd-1234',
    });
  });

  it('shows a wrong code', async () => {
    store.completeTwoFactor.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'INVALID_TWO_FACTOR_CODE', reason: 'x' },
      }),
    );
    const { type, el } = await render(twoFactor);
    await type('000000');
    expect(el.textContent).toContain('Nieprawidłowy kod.');
  });

  it('goes on to reactivation when the account is deactivated', async () => {
    store.completeTwoFactor.mockResolvedValue({
      kind: 'step',
      step: {
        code: 'ACCOUNT_DEACTIVATED',
        challenge: null,
        reactivation: 'r1',
        deletionAt: null,
      },
    });
    store.reactivate.mockResolvedValue({});
    const { type, el, fixture, signedIn } = await render(twoFactor);
    await type('123456');
    expect(el.textContent).toContain('Twoje konto jest dezaktywowane');

    el.querySelector<HTMLButtonElement>('[data-testid="reactivate"]')?.click();
    await fixture.whenStable();

    expect(store.reactivate).toHaveBeenCalledWith('r1');
    expect(signedIn).toHaveBeenCalled();
  });

  it('offers to restore an account scheduled for deletion', async () => {
    const { el } = await render({
      code: 'ACCOUNT_PENDING_DELETION',
      challenge: null,
      reactivation: 'r1',
      deletionAt: '2027-01-07T12:00:00Z',
    });
    expect(el.textContent).toContain('Konto zostanie usunięte');
    expect(el.textContent).toContain('Przywróć konto');
  });
});

describe('SignInStepPanel – no access to the second step', () => {
  const store = {
    completeTwoFactor: vi.fn(),
    reactivate: vi.fn(),
    requestTwoFactorDisableLink: vi.fn(),
  };

  beforeEach(() => {
    store.requestTwoFactorDisableLink.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  it('opens the request screen, prefilled, and sends the link', async () => {
    store.requestTwoFactorDisableLink.mockResolvedValue(undefined);
    const fixture = TestBed.createComponent(SignInStepPanel);
    fixture.componentRef.setInput('step', {
      code: 'TWO_FACTOR_REQUIRED',
      challenge: 'c1',
      reactivation: null,
      deletionAt: null,
    });
    fixture.componentRef.setInput('email', 'anna@example.com');
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    [...el.querySelectorAll('button')]
      .find(
        (b) => b.textContent?.trim() === 'Nie mam dostępu do drugiego kroku',
      )
      ?.click();
    await fixture.whenStable();
    expect(el.textContent).toContain('72 godziny');
    const input = el.querySelector<HTMLInputElement>('input[type="email"]');
    expect(input?.value).toBe('anna@example.com');
    el.querySelector('form')?.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
    expect(store.requestTwoFactorDisableLink).toHaveBeenCalledWith(
      'anna@example.com',
    );
    expect(el.textContent).toContain('wysłaliśmy na ten adres link');
  });
});
