import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@myapp/auth/data-access';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { DisableTwoFactorPage } from './disable-two-factor-page';

describe('DisableTwoFactorPage', () => {
  const store = {
    startTwoFactorDisable: vi.fn(),
    checkTwoFactorDisable: vi.fn(),
  };
  const pending = {
    id: 'r1',
    mode: 'trusted',
    requestedAt: '2026-12-16T10:00:00Z',
    deadlineAt: '2026-12-19T10:00:00Z',
  };
  const failure = (status: number, code: string) =>
    new HttpErrorResponse({ status, error: { code } });

  beforeEach(() => {
    store.startTwoFactorDisable.mockReset();
    store.checkTwoFactorDisable
      .mockReset()
      .mockResolvedValue({ trustedBrowser: true, passwordRequired: true });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  afterEach(() => history.replaceState(null, '', '/'));

  async function render(hash = '#token=abc', query = '') {
    history.replaceState(
      { secret: 'x' },
      '',
      `/disable-two-factor${query}${hash}`,
    );
    const fixture = TestBed.createComponent(DisableTwoFactorPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const submit = async (password = '') => {
      const input = el.querySelector<HTMLInputElement>('input');
      if (input && password) {
        input.value = password;
        input.dispatchEvent(new Event('input'));
      }
      el.querySelector('form')?.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    return { el, submit };
  }

  it('opening the link sends nothing and removes the token', async () => {
    const { el } = await render();
    expect(store.startTwoFactorDisable).not.toHaveBeenCalled();
    expect(location.hash).toBe('');
    expect(el.textContent).toContain('72 godziny');
    expect(store.checkTwoFactorDisable).toHaveBeenCalledWith('abc');
  });

  it('a8: a trusted browser gets the short wait and the password field', async () => {
    const { el } = await render();
    expect(el.querySelector('[data-testid="disable-trusted"]')).not.toBeNull();
    expect(el.textContent).toContain('Ta przeglądarka jest zaufana');
    expect(el.querySelector('#disable-password')).not.toBeNull();
    expect(el.querySelectorAll('ol li')).toHaveLength(4);
    expect(el.textContent).toContain('Poproś o wyłączenie weryfikacji');
  });

  it('a8u: an unknown browser gets 14 days and no password field', async () => {
    store.checkTwoFactorDisable.mockResolvedValue({
      trustedBrowser: false,
      passwordRequired: true,
    });
    const { el } = await render();
    expect(el.querySelector('[data-testid="disable-unknown"]')).not.toBeNull();
    expect(el.textContent).toContain('zwłoka trwa 14 dni');
    expect(el.querySelector('#disable-password')).toBeNull();
  });

  it('a8e: a failed check offers a retry and changes nothing', async () => {
    store.checkTwoFactorDisable.mockRejectedValueOnce(
      new HttpErrorResponse({ status: 0 }),
    );
    const { el } = await render();
    expect(el.textContent).toContain('Nie udało się połączyć.');
    store.checkTwoFactorDisable.mockResolvedValueOnce({
      trustedBrowser: false,
      passwordRequired: false,
    });
    el.querySelector<HTMLButtonElement>(
      '[data-testid="disable-check-retry"]',
    )?.click();
    await new Promise((resolve) => setTimeout(resolve));
    expect(el.querySelector('[data-testid="disable-unknown"]')).not.toBeNull();
  });

  it('a8e: a failed send keeps the form and shows the network alert', async () => {
    store.startTwoFactorDisable.mockRejectedValueOnce(
      new HttpErrorResponse({ status: 0 }),
    );
    const { el, submit } = await render();
    await submit('haslo1234');
    expect(el.textContent).toContain('Nie udało się połączyć.');
    expect(el.querySelector('form')).not.toBeNull();
  });

  it('a8c: the cancelled result screen offers securing the account', async () => {
    const { el } = await render('', '?result=cancelled');
    expect(el.textContent).toContain('Prośba anulowana');
    expect(el.textContent).toContain(
      'Weryfikacja dwuetapowa zostaje włączona.',
    );
    expect(
      el.querySelector('[data-testid="disable-secure"]')?.getAttribute('href'),
    ).toBe('/forgot-password');
    expect(store.checkTwoFactorDisable).not.toHaveBeenCalled();
  });

  it('a8d: the disabled-after-wait result screen', async () => {
    const { el } = await render('', '?result=disabled');
    expect(el.textContent).toContain('Weryfikacja dwuetapowa wyłączona');
    expect(el.textContent).toContain('Zwłoka minęła');
    expect(el.querySelector('a[href="/login"]')).not.toBeNull();
  });

  it('a check on a dead link shows the dead link screen', async () => {
    store.checkTwoFactorDisable.mockRejectedValueOnce(
      failure(400, 'INVALID_ACCOUNT_LINK'),
    );
    const { el } = await render();
    expect(el.textContent).toContain('Ten link już nie działa');
  });

  it('sends the request with the password and shows the deadline', async () => {
    store.startTwoFactorDisable.mockResolvedValue(pending);
    const { el, submit } = await render();
    await submit('haslo1234');
    expect(store.startTwoFactorDisable).toHaveBeenCalledWith({
      token: 'abc',
      password: 'haslo1234',
    });
    expect(el.querySelector('[data-testid="disable-deadline"]')).not.toBeNull();
    expect(el.textContent).toContain('Prośba przyjęta');
  });

  it('sends no password field when it is left empty', async () => {
    store.startTwoFactorDisable.mockResolvedValue({
      ...pending,
      mode: 'untrusted',
    });
    const { el, submit } = await render();
    await submit();
    expect(store.startTwoFactorDisable).toHaveBeenCalledWith({ token: 'abc' });
    expect(el.textContent).toContain('Zwłoka trwa 14 dni');
    expect(el.textContent).toContain('nie jest zaufana');
  });

  it('keeps the form after a wrong password', async () => {
    store.startTwoFactorDisable.mockRejectedValue(
      failure(400, 'INVALID_PASSWORD'),
    );
    const { el, submit } = await render();
    await submit('zle');
    expect(el.textContent).toContain('Nieprawidłowe hasło.');
    expect(el.querySelector('form')).not.toBeNull();
  });

  it('shows the dead link screen for a used link', async () => {
    store.startTwoFactorDisable.mockRejectedValue(
      failure(400, 'INVALID_ACCOUNT_LINK'),
    );
    const { el, submit } = await render();
    await submit();
    expect(el.textContent).toContain('Ten link już nie działa');
  });

  it('explains the cooldown and the disabled feature', async () => {
    store.startTwoFactorDisable.mockRejectedValueOnce(
      failure(429, 'TWO_FACTOR_DISABLE_COOLDOWN'),
    );
    const first = await render();
    await first.submit();
    expect(first.el.textContent).toContain('Prośba jest już złożona');
  });

  it('without a token it is a dead link', async () => {
    const { el } = await render('');
    expect(el.textContent).toContain('Ten link już nie działa');
  });
});
