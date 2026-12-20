import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { AuthApi, AuthStore } from '@myapp/auth/data-access';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';

import settingsPl from '../../i18n/pl.json';
import { SettingsActions } from '../actions/settings-actions';
import { SecurityPage } from './security-page';

function setup(options: {
  available: boolean;
  linked: boolean;
  google?: string;
  fragment?: string;
}) {
  TestBed.configureTestingModule({
    providers: [
      provideTanStackQuery(() => new QueryClient()),
      {
        provide: SettingsActions,
        useValue: {
          api: {
            account: async () => ({ google: { linked: options.linked } }),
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
            queryParamMap: convertToParamMap(
              options.google ? { google: options.google } : {},
            ),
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
  it('offers connecting Google as a button with the Google logo', async () => {
    setup({ available: true, linked: false });
    const el = await render();
    const link = el.querySelector<HTMLAnchorElement>(
      'a[href="/Identity/Google/Start?link=true"]',
    );
    expect(link?.hasAttribute('z-button')).toBe(true);
    expect(link?.textContent).toContain('Połącz z Google');
    expect(link?.querySelector('img')?.getAttribute('src')).toBe(
      '/icons/google.svg',
    );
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
