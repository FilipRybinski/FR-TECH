import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CookieConsentStore } from '@fr-tech/shared/state';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import legalEn from '../../i18n/en.json';
import legalPl from '../../i18n/pl.json';
import { STORAGE_ROWS, TERMS_SECTIONS } from '../legal-content';
import { TermsPage } from './terms-page';

describe('TermsPage', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideI18nTesting({ legal: legalPl })],
    });
  });
  afterEach(() => localStorage.clear());

  async function render() {
    const fixture = TestBed.createComponent(TermsPage);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el };
  }

  it('every section has a title and all its paragraphs in the translations', () => {
    expect(TERMS_SECTIONS).toHaveLength(13);
    const counts = TERMS_SECTIONS.map((s) => s.paragraphs.length);
    expect(counts).toEqual([4, 7, 3, 7, 4, 3, 2, 8, 7, 4, 4, 3, 4]);
  });

  it('renders the terms with contents and the provider data', async () => {
    const { el } = await render();
    expect(el.querySelector('h1')?.textContent).toContain(
      'Regulamin i polityka cookies',
    );
    expect(el.querySelectorAll('article > section')).toHaveLength(13);
    expect(el.querySelector('a[href="/terms#cookies"]')).not.toBeNull();
    expect(el.querySelector('#section-1')?.textContent).toContain(
      '[imię i nazwisko lub nazwa firmy]',
    );
    // No untranslated keys and no raw interpolation left.
    expect(el.textContent).not.toContain('legal.');
    expect(el.textContent).not.toContain('{{');
  });

  it('has stable anchors for the privacy and cookie sections', async () => {
    const { el } = await render();
    expect(el.querySelector('#privacy h2')?.textContent).toContain(
      'Dane osobowe',
    );
    expect(el.querySelector('#cookies h2')?.textContent).toContain(
      'Pliki cookies',
    );
  });

  it('lists every stored cookie and key, and opens the cookie settings', async () => {
    const { el } = await render();
    const rows = el.querySelectorAll('#cookies tbody tr');
    expect(rows).toHaveLength(STORAGE_ROWS.length);
    expect(el.querySelector('#cookies tbody')?.textContent).toContain(
      'refresh_token',
    );
    const browserRow = Array.from(rows).find(
      (row) => row.querySelector('th')?.textContent?.trim() === 'browser_id',
    );
    expect(browserRow?.textContent).toContain(
      legalPl.table.categories.necessary,
    );
    expect(browserRow?.textContent).toContain(
      legalPl.table.rows.browserId.purpose,
    );
    expect(browserRow?.textContent).toContain('do 400 dni');
    expect(legalEn.table.rows.browserId).toEqual({
      purpose:
        'Browser identifier. Recognises the browser you signed in from, so we can alert you to a sign-in from a new browser.',
      lifetime: 'up to 400 days',
    });
    const consent = TestBed.inject(CookieConsentStore);
    consent.acceptAll();
    el.querySelector<HTMLButtonElement>(
      '[data-testid="terms-cookie-settings"]',
    )?.click();
    expect(consent.settingsOpen()).toBe(true);
  });
});
