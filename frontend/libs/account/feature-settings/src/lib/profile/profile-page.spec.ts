import { TestBed } from '@angular/core/testing';
import { AccountApi } from '@fr-tech/account/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import settingsPl from '../../i18n/pl.json';
import { SettingsActions } from '../actions/settings-actions';
import { ProfilePage } from './profile-page';

const account = {
  id: 'u1',
  email: 'anna@example.com',
  createdAt: '2026-11-12T10:00:00Z',
  emailConfirmedAt: '2026-11-12T10:05:00Z',
  google: { linked: false, email: null },
};

describe('ProfilePage', () => {
  const api = { account: vi.fn(async () => account) };

  beforeEach(() => {
    api.account.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideTanStackQuery(() => new QueryClient()),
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
    return el;
  }

  it('shows the e-mail and its confirmation date, and no name fields', async () => {
    const el = await render();
    expect(
      el.querySelector('[data-testid="account-email"]')?.textContent,
    ).toContain('anna@example.com');
    expect(el.textContent).toContain('Potwierdzony 12.11.2026');
    expect(el.querySelector('input')).toBeNull();
  });
});
