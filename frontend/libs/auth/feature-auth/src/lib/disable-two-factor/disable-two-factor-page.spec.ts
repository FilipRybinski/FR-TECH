import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { DisableTwoFactorPage } from './disable-two-factor-page';

describe('DisableTwoFactorPage', () => {
  const store = {
    startTwoFactorDisable: vi.fn(),
    checkTwoFactorDisable: vi.fn(),
    cancelTwoFactorDisableByLink: vi.fn(),
    adminContact: vi.fn(),
  };
  const ask = (trustedBrowser: boolean, passwordRequired: boolean) => ({
    state: 'ask',
    trustedBrowser,
    passwordRequired,
    pending: null,
    maskedEmail: null,
  });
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
    store.cancelTwoFactorDisableByLink.mockReset();
    store.adminContact.mockReset().mockResolvedValue(null);
    store.checkTwoFactorDisable.mockReset().mockResolvedValue(ask(true, true));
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
    store.checkTwoFactorDisable.mockResolvedValue(ask(false, true));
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
    store.checkTwoFactorDisable.mockResolvedValueOnce(ask(false, false));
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

  it('a8c: a link whose request was cancelled shows the cancelled screen', async () => {
    store.checkTwoFactorDisable.mockResolvedValue({
      ...ask(true, true),
      state: 'cancelled',
      maskedEmail: 'a***@example.com',
    });
    const { el } = await render();
    expect(el.textContent).toContain('Prośba anulowana');
    expect(el.textContent).toContain(
      'Weryfikacja dwuetapowa zostaje włączona.',
    );
    // automatic cancelling sends no e-mail, so the screen promises none
    expect(el.textContent).not.toContain('potwierdzenie');
    expect(el.textContent).not.toContain('a***@example.com');
    expect(
      el.querySelector('[data-testid="disable-secure"]')?.getAttribute('href'),
    ).toBe('/forgot-password');
  });

  it('a8d: a link whose wait has passed shows the disabled screen', async () => {
    store.checkTwoFactorDisable.mockResolvedValue({
      ...ask(true, true),
      state: 'disabled',
    });
    const { el } = await render();
    expect(el.textContent).toContain('Weryfikacja dwuetapowa wyłączona');
    expect(el.textContent).toContain('Zwłoka minęła');
    expect(el.querySelector('a[href="/login"]')).not.toBeNull();
  });

  it('a link of a pending request shows its deadline and the cancel button', async () => {
    store.checkTwoFactorDisable.mockResolvedValue({
      ...ask(true, true),
      state: 'pending',
      pending,
    });
    const { el } = await render();
    expect(el.querySelector('[data-testid="disable-deadline"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="disable-cancel"]')).not.toBeNull();
  });

  it('the cancel button cancels through the link and shows a8c', async () => {
    store.startTwoFactorDisable.mockResolvedValue({
      pending,
      maskedEmail: null,
    });
    store.cancelTwoFactorDisableByLink.mockResolvedValue({
      ...ask(true, true),
      state: 'cancelled',
    });
    const { el, submit } = await render();
    await submit('haslo1234');
    el.querySelector<HTMLButtonElement>(
      '[data-testid="disable-cancel"]',
    )?.click();
    await new Promise((resolve) => setTimeout(resolve));
    expect(store.cancelTwoFactorDisableByLink).toHaveBeenCalledWith('abc');
    expect(el.textContent).toContain('Prośba anulowana');
  });

  it('a8: shows the administrator link only when an address is configured', async () => {
    store.adminContact.mockResolvedValue('admin@example.test');
    const { el } = await render();
    expect(
      el
        .querySelector('[data-testid="admin-contact-link"]')
        ?.getAttribute('href'),
    ).toBe('mailto:admin@example.test');
  });

  it('a8: without an address nothing about the administrator is shown', async () => {
    const { el } = await render();
    expect(el.querySelector('[data-testid="admin-contact-link"]')).toBeNull();
    expect(el.textContent).not.toContain('administrator');
  });

  it('a check on a dead link shows the dead link screen', async () => {
    store.checkTwoFactorDisable.mockRejectedValueOnce(
      failure(400, 'INVALID_ACCOUNT_LINK'),
    );
    const { el } = await render();
    expect(el.textContent).toContain('Ten link już nie działa');
  });

  it('sends the request with the password and shows the deadline', async () => {
    store.startTwoFactorDisable.mockResolvedValue({
      pending,
      maskedEmail: 'a***@example.com',
    });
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
      pending: { ...pending, mode: 'untrusted' },
      maskedEmail: null,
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
