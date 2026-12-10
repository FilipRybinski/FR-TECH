import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { AccountApi } from '@myapp/account/data-access';
import { authQueryKeys } from '@myapp/auth/data-access';
import { SnackbarStore } from '@myapp/shared/state';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import settingsPl from '../../i18n/pl.json';
import { SettingsActions } from '../actions/settings-actions';
import { ProfilePage } from './profile-page';

const account = {
  id: 'u1',
  email: 'anna@example.com',
  name: 'Anna',
  surname: 'Nowak',
  createdAt: '2026-11-12T10:00:00Z',
  emailConfirmedAt: '2026-11-12T10:05:00Z',
  google: { linked: false, email: null },
};

function required<T>(value: T | null | undefined): T {
  if (value === null || value === undefined) throw new Error('missing element');
  return value;
}

describe('ProfilePage', () => {
  const api = {
    account: vi.fn(async () => account),
    updateProfile: vi.fn(),
  };
  let queryClient: QueryClient;

  beforeEach(() => {
    api.account.mockClear();
    api.updateProfile.mockReset();
    queryClient = new QueryClient();
    TestBed.configureTestingModule({
      providers: [
        provideTanStackQuery(() => queryClient),
        provideI18nTesting({ settings: settingsPl }),
        { provide: AccountApi, useValue: api },
        {
          provide: SettingsActions,
          useValue: {
            open: vi.fn(),
            immediate: vi.fn(),
            busy: () => false,
            retryIn: () => 0,
          },
        },
      ],
    });
  });

  async function render() {
    const fixture = TestBed.createComponent(ProfilePage);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const input = (id: string) =>
      required(el.querySelector<HTMLInputElement>(`#${id}`));
    const type = async (id: string, value: string) => {
      input(id).value = value;
      input(id).dispatchEvent(new Event('input'));
      input(id).dispatchEvent(new Event('blur'));
      await fixture.whenStable();
    };
    const save = required(
      el.querySelector<HTMLButtonElement>('[data-testid="profile-save"]'),
    );
    return { fixture, el, input, type, save };
  }

  it('shows the account and keeps "Zapisz" off until something changes', async () => {
    const { el, input, save } = await render();
    expect(input('profile-name').value).toBe('Anna');
    expect(
      el.querySelector('[data-testid="account-email"]')?.textContent,
    ).toContain('anna@example.com');
    expect(el.textContent).toContain('Potwierdzony 12.11.2026');
    expect(save.disabled).toBe(true);
  });

  it('saves trimmed names, updates the session and confirms', async () => {
    const user = { ...account, name: 'Ola', role: 'User' };
    api.updateProfile.mockResolvedValue(user);
    const { fixture, type, save } = await render();
    await type('profile-name', '  Ola ');
    save.click();
    await fixture.whenStable();
    expect(api.updateProfile).toHaveBeenCalledWith({
      name: 'Ola',
      surname: 'Nowak',
    });
    expect(queryClient.getQueryData(authQueryKeys.session())).toEqual(user);
    expect(TestBed.inject(SnackbarStore).messages().at(-1)).toMatchObject({
      variant: 'success',
      title: 'Zapisano zmiany',
    });
  });

  it('checks the rules before sending (empty, too long, control characters)', async () => {
    const { fixture, el, type, save } = await render();
    await type('profile-name', '   ');
    await type('profile-surname', 'x'.repeat(51));
    save.click();
    await fixture.whenStable();
    expect(api.updateProfile).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Podaj imię.');
    expect(el.textContent).toContain('Maksymalnie 50 znaków.');

    await type('profile-name', `An${String.fromCharCode(9)}na`);
    expect(el.textContent).toContain('Usuń znaki specjalne');
  });

  it('shows a field error reported by the backend', async () => {
    api.updateProfile.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: {
          code: 'VALIDATION_FAILED',
          errors: { surname: [{ code: 'INVALID_CHARACTERS', message: 'x' }] },
        },
      }),
    );
    const { fixture, el, type, save } = await render();
    await type('profile-surname', 'Kowalska');
    save.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('#profile-surname-error')?.textContent).toContain(
      'Usuń znaki specjalne',
    );
  });

  it('"Anuluj" brings back the saved values', async () => {
    const { fixture, el, input, type } = await render();
    await type('profile-name', 'Ola');
    const cancel = required(
      [...el.querySelectorAll('button')].find((b) =>
        b.textContent?.includes('Anuluj'),
      ),
    );
    cancel.click();
    await fixture.whenStable();
    expect(input('profile-name').value).toBe('Anna');
  });
});
