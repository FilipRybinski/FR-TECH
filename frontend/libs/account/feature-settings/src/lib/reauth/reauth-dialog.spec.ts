import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AccountApi } from '@fr-tech/account/data-access';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import settingsPl from '../../i18n/pl.json';
import { SettingsActions } from '../actions/settings-actions';
import { ReauthDialog } from './reauth-dialog';
import { ReauthFlow, type ReauthContext, type ReauthView } from './reauth-flow';

describe('ReauthDialog', () => {
  const flow = {
    context: signal<ReauthContext | null>('email'),
    view: signal<ReauthView>('password'),
    expired: signal(false),
    busy: signal(false),
    problem: signal<string | null>(null),
    attemptsLeft: signal<number | null>(null),
    hasPassword: signal(true),
    googleLinked: signal(true),
    hasRecoveryCodes: signal(true),
    lockLeft: signal(0),
    resendLeft: signal(0),
    submitPassword: vi.fn(async () => undefined),
    goTo: vi.fn(),
    cancel: vi.fn(),
    startGoogle: vi.fn(),
  };

  const adminContact = vi.fn(async (): Promise<string | null> => null);

  async function renderFixture() {
    TestBed.configureTestingModule({
      providers: [
        provideTanStackQuery(() => new QueryClient()),
        provideI18nTesting({ settings: settingsPl }),
        { provide: ReauthFlow, useValue: flow },
        { provide: AuthStore, useValue: { adminContact } },
        { provide: SettingsActions, useValue: { sendDisableLink: vi.fn() } },
        {
          provide: AccountApi,
          useValue: {
            account: async () => ({ email: 'anna@example.com' }),
          },
        },
      ],
    });
    return TestBed.createComponent(ReauthDialog);
  }

  async function render(): Promise<HTMLElement> {
    const fixture = await renderFixture();
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return document.body;
  }

  beforeEach(() => {
    flow.context.set('email');
    flow.view.set('password');
    flow.expired.set(false);
    flow.problem.set(null);
    flow.attemptsLeft.set(null);
    flow.lockLeft.set(0);
    vi.clearAllMocks();
  });

  afterEach(() => TestBed.resetTestingModule());

  it('asks for the password under "Potwierdź, że to Ty" (c1)', async () => {
    const body = await render();
    expect(
      body.querySelector('[data-testid="reauth-title"]')?.textContent,
    ).toContain('Potwierdź, że to Ty');
    expect(body.querySelector('#reauth-password')).not.toBeNull();
  });

  it('shows the wrong password with the attempts left (c6)', async () => {
    flow.problem.set('password');
    flow.attemptsLeft.set(2);
    const body = await render();
    const error = body.querySelector('[data-testid="reauth-password-error"]');
    expect(error?.textContent).toContain('Hasło jest nieprawidłowe');
    expect(
      body.querySelector('#reauth-password')?.getAttribute('aria-invalid'),
    ).toBe('true');
  });

  it('shows the offline notice and keeps the field (c1n)', async () => {
    flow.problem.set('network');
    const body = await render();
    expect(body.querySelector('[data-testid="reauth-offline"]')).not.toBeNull();
    expect(body.querySelector('#reauth-password')).not.toBeNull();
  });

  it('shows the timer when locked (c8)', async () => {
    flow.view.set('locked');
    flow.lockLeft.set(125);
    const body = await render();
    expect(body.querySelector('[role="timer"]')?.textContent).toContain('2:05');
  });

  it('c5n/cx: Escape closes the window and the focus goes back to the button that opened it', async () => {
    flow.context.set(null);
    const opener = document.createElement('button');
    document.body.append(opener);
    opener.focus();
    flow.cancel.mockImplementationOnce(() => flow.context.set(null));
    const fixture = await renderFixture();
    flow.context.set('email');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(document.querySelector('[role="dialog"]')).not.toBeNull();
    document.body.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }),
    );
    await vi.waitFor(() => expect(flow.cancel).toHaveBeenCalled());
    fixture.detectChanges();
    await vi.waitFor(() => expect(document.activeElement).toBe(opener));
    opener.remove();
  });

  it('closes through the flow on cancel', async () => {
    const body = await render();
    const cancel = [...body.querySelectorAll('button')].find(
      (button) => button.textContent?.trim() === 'Anuluj',
    );
    cancel?.click();
    expect(flow.cancel).toHaveBeenCalled();
  });

  it('c5n: without a configured address nothing about the administrator is shown', async () => {
    flow.view.set('noCodes');
    const body = await render();
    expect(body.querySelector('[data-testid="admin-contact-link"]')).toBeNull();
    expect(body.querySelector('[data-testid="admin-contact-note"]')).toBeNull();
    expect(body.textContent).not.toContain('administrator');
  });

  it('c5n: a configured address shows "Napisz do administratora"', async () => {
    adminContact.mockResolvedValueOnce('admin@example.test');
    flow.view.set('noCodes');
    const body = await render();
    const link = body.querySelector('[data-testid="admin-contact-link"]');
    expect(link?.getAttribute('href')).toBe('mailto:admin@example.test');
    expect(link?.textContent).toContain('Napisz do administratora');
  });

  it('c5n: header has the shield tile, a Polish close X and no second library close button', async () => {
    flow.view.set('noCodes');
    const body = await render();
    expect(
      body.querySelector('[data-testid="reauth-head-tile"]'),
    ).not.toBeNull();
    const x = body.querySelector('[data-testid="reauth-close-x"]');
    expect(x?.getAttribute('aria-label')).toBe('Zamknij');
    expect(
      body.querySelector('[data-testid="z-close-header-button"]'),
    ).toBeNull();
    x?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    expect(flow.cancel).toHaveBeenCalled();
  });

  it('c5n: the primary action and the text close button are in the window', async () => {
    flow.view.set('noCodes');
    const body = await render();
    expect(
      body.querySelector('[data-testid="reauth-no-codes-alert"]'),
    ).not.toBeNull();
    expect(body.querySelector('[data-reauth-focus]')?.textContent).toContain(
      'Poproś o wyłączenie weryfikacji',
    );
    expect(
      body
        .querySelector('[data-testid="reauth-no-codes-close"]')
        ?.textContent?.trim(),
    ).toBe('Zamknij');
  });

  it('c5n: entry under prefers-reduced-motion has no transition or start offset (important, beats the panel CSS)', async () => {
    flow.view.set('noCodes');
    const body = await render();
    const panel = body.querySelector('[data-slot="dialog-content"]');
    const classes = panel?.className ?? '';
    for (const rule of [
      'motion-reduce:transition-none!',
      'motion-reduce:starting:opacity-100!',
      'motion-reduce:starting:transform-none!',
      'max-sm:motion-reduce:starting:translate-y-0!',
    ])
      expect(classes).toContain(rule);
    expect(classes).toContain('sm:max-w-[440px]');
  });
});
