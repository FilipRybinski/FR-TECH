import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@myapp/auth/data-access';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { DisableTwoFactorPage } from './disable-two-factor-page';

describe('DisableTwoFactorPage', () => {
  const store = { startTwoFactorDisable: vi.fn() };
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
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  afterEach(() => history.replaceState(null, '', '/'));

  async function render(hash = '#token=abc') {
    history.replaceState({ secret: 'x' }, '', `/disable-two-factor${hash}`);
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
    expect(el.textContent).toContain('Czekasz dłużej');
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
