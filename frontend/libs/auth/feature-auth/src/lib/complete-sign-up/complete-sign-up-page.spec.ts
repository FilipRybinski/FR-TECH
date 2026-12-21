import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { TermsReload } from '../shared/terms-reload';
import { CompleteSignUpPage } from './complete-sign-up-page';

const PASSWORD = 'haslo1234';

describe('CompleteSignUpPage', () => {
  const store = { completeSignUp: vi.fn() };
  const termsReload = { prepare: vi.fn(), reload: vi.fn() };

  beforeEach(() => {
    store.completeSignUp.mockReset();
    termsReload.prepare.mockReset();
    termsReload.reload.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
        { provide: TermsReload, useValue: termsReload },
      ],
    });
  });

  afterEach(() => history.replaceState(null, '', '/'));

  async function render(hash = '#token=abc') {
    history.replaceState({ secret: 'x' }, '', `/complete-sign-up${hash}`);
    const fixture = TestBed.createComponent(CompleteSignUpPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const type = async (id: string, value: string) => {
      const input = el.querySelector<HTMLInputElement>(id);
      if (input) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
      await fixture.whenStable();
    };
    const click = async (text: string) => {
      [...el.querySelectorAll<HTMLElement>('button, a')]
        .find((node) => node.textContent?.trim() === text)
        ?.click();
      await fixture.whenStable();
    };
    const toTerms = async () => {
      await type('#complete-password', PASSWORD);
      await type('#complete-confirmPassword', PASSWORD);
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    const tick = async () => {
      el.querySelector<HTMLInputElement>('#complete-terms')?.click();
      await fixture.whenStable();
    };
    return { el, type, click, toTerms, tick, fixture };
  }

  it('opening the link sends nothing and removes the token from the address and history', async () => {
    const { el } = await render();
    expect(store.completeSignUp).not.toHaveBeenCalled();
    expect(location.hash).toBe('');
    expect(history.state).toBeNull();
    expect(el.textContent).toContain('Krok 2 z 3');
    expect(
      el.querySelector('input[autocomplete="new-password"]'),
    ).not.toBeNull();
  });

  it('shows "Link jest niedostępny" without a token (refresh, back, copied address)', async () => {
    const { el } = await render('');
    expect(el.textContent).toContain('Link jest niedostępny');
    expect(el.querySelector('a[href="/register"]')).not.toBeNull();
  });

  it('goes from the password to the Terms with no request', async () => {
    const { el, toTerms } = await render();
    await toTerms();
    expect(store.completeSignUp).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Krok 3 z 3');
    expect(
      el.querySelector('[data-testid="complete-terms-version"]')?.textContent,
    ).toContain('Wersja regulaminu: 2026-12-07');
    expect(el.querySelector('aside')?.textContent).not.toContain(
      'Adres e-mail wystarczy',
    );
    expect(el.textContent).toContain('Utwórz konto');
  });

  it('needs the Terms ticked, then creates the account with the version and shows it active', async () => {
    store.completeSignUp.mockResolvedValue(undefined);
    const { el, toTerms, click, tick } = await render();
    await toTerms();
    await click('Utwórz konto');
    expect(store.completeSignUp).not.toHaveBeenCalled();
    expect(el.querySelector('#complete-terms-error')).not.toBeNull();
    await tick();
    await click('Utwórz konto');
    expect(store.completeSignUp).toHaveBeenCalledWith({
      token: 'abc',
      password: PASSWORD,
      acceptTerms: true,
      termsVersion: '2026-12-07',
    });
    expect(el.textContent).toContain('Konto jest aktywne');
    expect(el.querySelector('a[href="/login"]')).not.toBeNull();
  });

  it('an unavailable link (400 InvalidAccountLink) clears the data', async () => {
    store.completeSignUp.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'InvalidAccountLink', reason: 'x' },
      }),
    );
    const { el, toTerms, click, tick } = await render();
    await toTerms();
    await tick();
    await click('Utwórz konto');
    expect(el.textContent).toContain('Link jest niedostępny');
  });

  it('changed Terms (409): reloads to /register?terms=changed once the new version is ready', async () => {
    store.completeSignUp.mockRejectedValue(
      new HttpErrorResponse({
        status: 409,
        error: { code: 'TERMS_CHANGED', reason: 'x' },
      }),
    );
    termsReload.prepare.mockResolvedValue(true);
    const { toTerms, click, tick } = await render();
    await toTerms();
    await tick();
    await click('Utwórz konto');
    expect(termsReload.reload).toHaveBeenCalledTimes(1);
  });

  it('changed Terms without a new version: no reload, "Nie udało się aktywować konta"', async () => {
    store.completeSignUp.mockRejectedValue(
      new HttpErrorResponse({
        status: 409,
        error: { code: 'TERMS_CHANGED', reason: 'x' },
      }),
    );
    termsReload.prepare.mockResolvedValue(false);
    const { el, toTerms, click, tick } = await render();
    await toTerms();
    await tick();
    await click('Utwórz konto');
    expect(termsReload.reload).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Nie udało się aktywować konta');
  });

  it('a server error (503) shows the failure screen', async () => {
    store.completeSignUp.mockRejectedValue(
      new HttpErrorResponse({ status: 503 }),
    );
    const { el, toTerms, click, tick } = await render();
    await toTerms();
    await tick();
    await click('Utwórz konto');
    expect(el.textContent).toContain('Nie udało się aktywować konta');
  });

  it('links the Terms and the privacy information in a new tab', async () => {
    const { el, toTerms } = await render();
    await toTerms();
    expect(
      el
        .querySelector('[data-testid="complete-terms-link"]')
        ?.getAttribute('target'),
    ).toBe('_blank');
    expect(el.querySelector('a[href="/terms#privacy"]')).not.toBeNull();
  });
});
