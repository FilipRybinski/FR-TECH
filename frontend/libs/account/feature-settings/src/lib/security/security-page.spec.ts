import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { AuthApi, AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import settingsPl from '../../i18n/pl.json';
import { SettingsActions } from '../actions/settings-actions';
import { ReauthFlow } from '../reauth/reauth-flow';
import { SecurityPage } from './security-page';

const reauth = {
  require: vi.fn(async () => false),
  announceConfirmed: vi.fn(),
};
const open = vi.fn();

function setup(options: {
  available: boolean;
  linked: boolean;
  google?: string;
  email?: string;
  reauth?: string;
  ctx?: string;
  fragment?: string;
}) {
  TestBed.configureTestingModule({
    providers: [
      provideTanStackQuery(() => new QueryClient()),
      { provide: ReauthFlow, useValue: reauth },
      {
        provide: SettingsActions,
        useValue: {
          open,
          notify: vi.fn(),
          api: {
            account: async () => ({
              google: { linked: options.linked, email: options.email ?? null },
            }),
            sessions: async () => [],
          },
        },
      },
      provideI18nTesting({ settings: settingsPl }),
      {
        provide: AuthApi,
        useValue: { googleAvailable: async () => options.available },
      },
      {
        provide: AuthStore,
        useValue: { user: signal({ googleLinked: options.linked }) },
      },
      {
        provide: ActivatedRoute,
        useValue: {
          snapshot: {
            fragment: options.fragment ?? null,
            queryParamMap: convertToParamMap({
              ...(options.google ? { google: options.google } : {}),
              ...(options.reauth ? { reauth: options.reauth } : {}),
              ...(options.ctx ? { ctx: options.ctx } : {}),
            }),
          },
        },
      },
    ],
  });
}

async function render() {
  const fixture = TestBed.createComponent(SecurityPage);
  await fixture.whenStable();
  fixture.detectChanges();
  const el: HTMLElement = fixture.nativeElement;
  return el;
}

describe('SecurityPage – Google account', () => {
  beforeEach(() => {
    reauth.require.mockClear();
    open.mockClear();
  });

  it('b10n: a not connected row with Połącz and the note', async () => {
    setup({ available: true, linked: false });
    const el = await render();
    const card = el.querySelector('[data-testid="google-card"]');
    expect(card?.querySelector('h2')?.textContent).toContain('Połączone konta');
    expect(card?.querySelector('img')?.getAttribute('src')).toBe(
      '/icons/google.svg',
    );
    expect(card?.textContent).toContain('Niepołączone');
    expect(card?.textContent).toContain(
      'Połączenie zaczyna się od potwierdzenia, że to Ty.',
    );
    expect(el.querySelector('[data-testid="google-unlink"]')).toBeNull();
    const connect = el.querySelector<HTMLButtonElement>(
      '[data-testid="google-connect"]',
    );
    expect(connect?.textContent).toContain('Połącz');
    connect?.click();
    expect(reauth.require).toHaveBeenCalledWith('link');
  });

  it('b10: a connected row with the address, Odłącz and the note', async () => {
    setup({ available: true, linked: true, email: 'anna@example.com' });
    const el = await render();
    const card = el.querySelector('[data-testid="google-card"]');
    expect(card?.textContent).toContain('anna@example.com');
    expect(card?.textContent).toContain(
      'Odłączenie wymaga potwierdzenia hasłem lub kodem z e-maila.',
    );
    expect(el.querySelector('[data-testid="google-connect"]')).toBeNull();
    el.querySelector<HTMLButtonElement>(
      '[data-testid="google-unlink"]',
    )?.click();
    expect(open).toHaveBeenCalledWith('unlink');
  });

  it('resumes the action after a Google confirmation', async () => {
    setup({ available: false, linked: true, reauth: 'done', ctx: 'dis' });
    await render();
    expect(open).toHaveBeenCalledWith('unlink');
    // cact: only announced to screen readers; the page shows no notification.
    expect(reauth.announceConfirmed).toHaveBeenCalled();
  });

  it('opens the wrong-account screen after a Google mismatch', async () => {
    setup({ available: false, linked: true, reauth: 'failed', ctx: 'email' });
    await render();
    expect(reauth.require).toHaveBeenCalledWith('email', 'googleWrong');
  });

  it('shows a connected account, and the fresh link after the redirect', async () => {
    setup({ available: true, linked: true, google: 'linked' });
    const el = await render();
    expect(el.querySelector('a[href^="/Identity/Google/Start"]')).toBeNull();
    expect(
      el.querySelector('[data-testid="google-linked"]')?.textContent,
    ).toContain('Połączono konto Google.');
  });

  it('explains a failed link', async () => {
    setup({ available: true, linked: false, google: 'failed' });
    const el = await render();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Nie udało się połączyć konta Google',
    );
  });
});

describe('SecurityPage – password card anchor', () => {
  it('scrolls to the password card and focuses it for #password', async () => {
    const scroll = vi.fn();
    HTMLElement.prototype.scrollIntoView = scroll;
    setup({ available: false, linked: false, fragment: 'password' });
    const fixture = TestBed.createComponent(SecurityPage);
    document.body.append(fixture.nativeElement);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    const card = fixture.nativeElement.querySelector('#password');
    expect(card).not.toBeNull();
    expect(document.activeElement).toBe(card);
    expect(scroll).toHaveBeenCalled();
    fixture.nativeElement.remove();
  });

  it('does not steal focus without the fragment', async () => {
    setup({ available: false, linked: false });
    const el = await render();
    expect(document.activeElement).not.toBe(el.querySelector('#password'));
  });
});

describe('SecurityPage – "On this page" shortcuts', () => {
  it('lists only visible cards in document order and focuses the heading', async () => {
    const scroll = vi.fn();
    HTMLElement.prototype.scrollIntoView = scroll;
    setup({ available: false, linked: false });
    const fixture = TestBed.createComponent(SecurityPage);
    document.body.append(fixture.nativeElement);
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const links = [...el.querySelectorAll<HTMLAnchorElement>('details nav a')];
    const ids = links.map((a) => a.getAttribute('href'));
    expect(ids).toEqual([
      '#st-password',
      '#st-two-factor',
      '#st-google',
      '#st-sessions',
    ]);
    expect(el.querySelector('details summary')?.textContent).toContain(
      'Na tej stronie',
    );
    links[3].click();
    expect(document.activeElement).toBe(el.querySelector('#st-sessions'));
    expect(scroll).toHaveBeenCalled();
    el.remove();
  });
});
