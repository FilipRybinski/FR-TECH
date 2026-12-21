import { TestBed } from '@angular/core/testing';
import { Meta } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { GoogleFailedPage } from './google-failed-page';

describe('GoogleFailedPage', () => {
  it('b9: a generic message, Google again, or the e-mail code', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideI18nTesting({ auth: authPl })],
    });
    const fixture = TestBed.createComponent(GoogleFailedPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Nie udało się zalogować przez Google');
    expect(el.textContent).toContain(
      'Spróbuj ponownie albo wybierz inny sposób logowania.',
    );
    expect(
      el
        .querySelector('[data-testid="google-failed-retry"]')
        ?.getAttribute('href'),
    ).toBe('/Identity/Google/Start');
    expect(
      el
        .querySelector('[data-testid="google-failed-code"]')
        ?.getAttribute('href'),
    ).toBe('/login?method=code');
    const code = el.querySelector('[data-testid="google-failed-code"]');
    expect(code?.getAttribute('role')).toBeNull();
    expect(code?.tagName).toBe('A');
    expect(TestBed.inject(Meta).getTag('name="robots"')?.content).toBe(
      'noindex',
    );
  });
});
