import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { AuthApi, AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import settingsPl from '../../i18n/pl.json';
import { SettingsActions } from '../actions/settings-actions';
import { ReauthFlow } from '../reauth/reauth-flow';
import { SecurityPage } from './security-page';

const pending = {
  id: 'r1',
  mode: 'trusted',
  requestedAt: '2026-12-16T10:00:00Z',
  deadlineAt: '2026-12-19T10:00:00Z',
};
const browsers = [
  {
    id: 'b1',
    label: 'Chrome na Windows',
    trustedAt: '2026-12-01T10:00:00Z',
    lastUsedAt: '2026-12-15T10:00:00Z',
    expiresAt: '2027-01-01T10:00:00Z',
    current: true,
  },
  {
    id: 'b2',
    label: 'Safari na macOS',
    trustedAt: '2026-12-02T10:00:00Z',
    lastUsedAt: '2026-12-10T10:00:00Z',
    expiresAt: '2027-01-01T10:00:00Z',
    current: false,
  },
];

describe('SecurityPage – delayed switch-off and trusted browsers', () => {
  const actions = {
    api: {
      account: vi.fn(),
      sessions: async () => [],
      trustedBrowsers: vi.fn(async () => browsers),
      removeTrustedBrowser: vi.fn(async () => undefined),
      removeAllTrustedBrowsers: vi.fn(async () => undefined),
    },
    busy: signal(false),
    retryIn: signal(0),
    run: vi.fn(async (operation: () => Promise<unknown>) => ({
      value: await operation(),
    })),
    immediate: vi.fn(async () => undefined),
    sendDisableLink: vi.fn(async () => undefined),
    open: vi.fn(),
  };

  function setup(twoFactorDisable: typeof pending | null) {
    actions.api.account.mockResolvedValue({
      email: 'anna@example.com',
      hasPassword: true,
      twoFactorEnabled: true,
      recoveryCodesLeft: 3,
      google: { linked: false },
      twoFactorDisable,
    });
    TestBed.configureTestingModule({
      providers: [
        provideTanStackQuery(() => new QueryClient()),
        { provide: SettingsActions, useValue: actions },
        { provide: ReauthFlow, useValue: { require: vi.fn(async () => true) } },
        provideI18nTesting({ settings: settingsPl }),
        { provide: AuthApi, useValue: { googleAvailable: async () => false } },
        { provide: AuthStore, useValue: { user: signal({}) } },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap({}) } },
        },
      ],
    });
  }

  async function render() {
    const fixture = TestBed.createComponent(SecurityPage);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const click = async (text: string) => {
      [...el.querySelectorAll('button')]
        .find((b) => b.textContent?.trim() === text)
        ?.click();
      await fixture.whenStable();
    };
    return { el, click };
  }

  beforeEach(() => vi.clearAllMocks());

  it('shows the waiting request with its deadline and cancels it', async () => {
    setup(pending);
    const { el, click } = await render();
    const box = el.querySelector('[data-testid="disable-pending"]');
    expect(box?.textContent).toContain('Trwa prośba o wyłączenie');
    expect(box?.textContent).toContain('2026');
    await click('Anuluj prośbę');
    expect(actions.immediate).toHaveBeenCalledWith('cancelDisable');
  });

  it('offers "no access" that mails the link to the account address', async () => {
    setup(null);
    const { el, click } = await render();
    expect(el.querySelector('[data-testid="disable-pending"]')).toBeNull();
    await click('Nie mam dostępu do drugiego kroku');
    expect(actions.sendDisableLink).toHaveBeenCalledWith('anna@example.com');
  });

  it('lists trusted browsers and removes one or all', async () => {
    setup(null);
    const { el, click } = await render();
    const card = el.querySelector('[data-testid="trusted-browsers"]');
    expect(card?.textContent).toContain('Chrome na Windows');
    expect(card?.textContent).toContain('Ta przeglądarka');
    await click('Usuń wszystkie');
    expect(actions.api.removeAllTrustedBrowsers).toHaveBeenCalled();
    [...el.querySelectorAll('[data-testid="trusted-browsers"] li button')]
      .find((b) => b.textContent?.trim() === 'Usuń')
      ?.dispatchEvent(new Event('click'));
    await Promise.resolve();
    expect(actions.api.removeTrustedBrowser).toHaveBeenCalledWith('b1');
  });
});
