import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Meta } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { NotMePage } from './not-me-page';

describe('NotMePage', () => {
  const store = {
    checkTwoFactorDisableNotMe: vi.fn(),
    confirmTwoFactorDisableNotMe: vi.fn(),
  };
  const invalid = () =>
    new HttpErrorResponse({
      status: 400,
      error: { code: 'INVALID_ACCOUNT_LINK' },
    });

  beforeEach(() => {
    store.checkTwoFactorDisableNotMe.mockReset();
    store.confirmTwoFactorDisableNotMe.mockReset();
    store.checkTwoFactorDisableNotMe.mockResolvedValue('2026-12-30T10:00:00Z');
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
    history.replaceState({ secret: 'x' }, '', `/not-me${hash}`);
    const fixture = TestBed.createComponent(NotMePage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const click = async (selector: string) => {
      el.querySelector<HTMLElement>(selector)?.click();
      await fixture.whenStable();
    };
    return { el, click, fixture };
  }

  it('checks the link on entry, changes nothing and removes the token', async () => {
    const { el } = await render();
    expect(store.checkTwoFactorDisableNotMe).toHaveBeenCalledWith('abc');
    expect(store.confirmTwoFactorDisableNotMe).not.toHaveBeenCalled();
    expect(location.hash).toBe('');
    expect(el.textContent).toContain(
      'odłączymy połączenia Google z ostatnich 7 dni',
    );
    expect(el.textContent).toContain('Zabezpiecz konto');
    expect(TestBed.inject(Meta).getTag('name="robots"')?.content).toBe(
      'noindex',
    );
  });

  it('secures the account after the click and shows the result', async () => {
    store.confirmTwoFactorDisableNotMe.mockResolvedValue(undefined);
    const { el, click } = await render();
    await click('[data-testid="not-me-confirm"]');
    expect(store.confirmTwoFactorDisableNotMe).toHaveBeenCalledWith('abc');
    expect(el.textContent).toContain('Konto zabezpieczone');
    expect(el.querySelector('a[href="/login"]')).not.toBeNull();
  });

  it('shows the dead link screen for an invalid or used link', async () => {
    store.checkTwoFactorDisableNotMe.mockRejectedValue(invalid());
    const { el } = await render();
    expect(el.textContent).toContain('Ten link już nie działa');
    expect(el.querySelector('[data-testid="not-me-confirm"]')).toBeNull();
  });

  it('shows the dead link screen when the link was used in between', async () => {
    store.confirmTwoFactorDisableNotMe.mockRejectedValue(invalid());
    const { el, click } = await render();
    await click('[data-testid="not-me-confirm"]');
    expect(el.textContent).toContain('Ten link już nie działa');
  });

  it('offers a retry after a server error', async () => {
    store.checkTwoFactorDisableNotMe.mockRejectedValueOnce(
      new HttpErrorResponse({ status: 503 }),
    );
    const { el, fixture } = await render();
    expect(el.textContent).toContain('Nie udało się sprawdzić linku');
    [...el.querySelectorAll('button')]
      .find((b) => b.textContent?.trim() === 'Spróbuj ponownie')
      ?.click();
    await fixture.whenStable();
    expect(el.textContent).toContain('Zabezpiecz konto');
  });

  it('d7: the dead link explains why and offers a new password', async () => {
    const { el } = await render('');
    expect(el.textContent).toContain('działa jeden raz i przez 7 dni');
    expect(
      el.querySelector('[data-testid="not-me-reset"]')?.getAttribute('href'),
    ).toBe('/forgot-password');
    expect(el.textContent).toContain('Ustaw nowe hasło');
  });

  it('without a token it is a dead link', async () => {
    const { el } = await render('');
    expect(store.checkTwoFactorDisableNotMe).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Ten link już nie działa');
  });
});
