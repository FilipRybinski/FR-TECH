import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { AccountLinkPage, type AccountLinkKind } from './account-link-page';

describe('AccountLinkPage', () => {
  const store = {
    confirmEmailChange: vi.fn(),
    confirmAccountAction: vi.fn(),
    isAuthenticated: vi.fn(() => false),
    refreshSession: vi.fn(),
  };

  beforeEach(() => {
    vi.clearAllMocks();
    store.isAuthenticated.mockReturnValue(false);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideI18nTesting({ auth: authPl }),
        { provide: AuthStore, useValue: store },
      ],
    });
  });

  async function render(kind: AccountLinkKind, token?: string) {
    const fixture = TestBed.createComponent(AccountLinkPage);
    fixture.componentRef.setInput('kind', kind);
    fixture.componentRef.setInput('token', token);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    return el;
  }

  it('confirms the new address once and signs this browser out', async () => {
    store.confirmEmailChange.mockResolvedValue('nowy@example.com');
    store.isAuthenticated.mockReturnValue(true);
    const el = await render('emailChange', 't1');

    expect(store.confirmEmailChange).toHaveBeenCalledTimes(1);
    expect(store.confirmEmailChange).toHaveBeenCalledWith('t1');
    expect(el.textContent).toContain('Adres e-mail zmieniony');
    expect(el.textContent).toContain('nowy@example.com');
    expect(store.refreshSession).toHaveBeenCalled();
  });

  it('shows an expired link', async () => {
    store.confirmEmailChange.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'InvalidAccountLink', reason: 'x' },
      }),
    );
    const el = await render('emailChange', 't1');
    expect(el.textContent).toContain('Link jest nieaktualny');
  });

  it('says when the address was taken in the meantime', async () => {
    store.confirmEmailChange.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'EMAIL_TAKEN', reason: 'x' },
      }),
    );
    const el = await render('emailChange', 't1');
    expect(el.textContent).toContain('Ten adres jest już zajęty');
  });

  it('confirms a deletion with its date', async () => {
    store.confirmAccountAction.mockResolvedValue({
      action: 'delete',
      deletionAt: '2027-01-07T12:00:00Z',
    });
    const el = await render('accountAction', 't2');
    expect(el.textContent).toContain('Konto zaplanowane do usunięcia');
  });

  it('confirms a deactivation', async () => {
    store.confirmAccountAction.mockResolvedValue({ action: 'deactivate' });
    const el = await render('accountAction', 't2');
    expect(el.textContent).toContain('Konto dezaktywowane');
  });

  it('treats a missing token as expired without calling the API', async () => {
    const el = await render('accountAction');
    expect(store.confirmAccountAction).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Link jest nieaktualny');
  });
});
