import { TestBed } from '@angular/core/testing';

import {
  COOKIE_CONSENT_KEY,
  functionalStorageAllowed,
  readCookieConsent,
} from './cookie-consent-storage';
import { CookieConsentStore } from './cookie-consent.store';

function setup() {
  TestBed.configureTestingModule({});
  return TestBed.inject(CookieConsentStore);
}

describe('CookieConsentStore', () => {
  beforeEach(() => localStorage.clear());

  it('shows the banner until the visitor decides', () => {
    const store = setup();
    expect(store.visible()).toBe(true);
    expect(store.consent()).toBeNull();
    expect(functionalStorageAllowed()).toBe(false);
  });

  it('accepting all allows functional storage and hides the banner', () => {
    const store = setup();
    store.acceptAll();
    expect(store.visible()).toBe(false);
    expect(store.consent()?.functional).toBe(true);
    expect(functionalStorageAllowed()).toBe(true);
  });

  it('necessary only refuses functional storage and clears it', () => {
    localStorage.setItem('sidebar.collapsed', 'true');
    localStorage.setItem('notifications.read', '["a"]');
    localStorage.setItem('fr-dashboard:user-1', '{}');
    localStorage.setItem('theme', 'light');
    const store = setup();
    store.acceptNecessaryOnly();
    expect(store.visible()).toBe(false);
    expect(functionalStorageAllowed()).toBe(false);
    expect(localStorage.getItem('sidebar.collapsed')).toBeNull();
    expect(localStorage.getItem('notifications.read')).toBeNull();
    expect(localStorage.getItem('fr-dashboard:user-1')).toBeNull();
    // Necessary storage stays.
    expect(localStorage.getItem('theme')).toBe('light');
  });

  it('remembers the decision and reopens it from the settings', () => {
    setup().save(true);
    TestBed.resetTestingModule();
    const store = setup();
    expect(store.visible()).toBe(false);
    store.openSettings();
    expect(store.visible()).toBe(true);
    expect(store.settingsOpen()).toBe(true);
    store.save(false);
    expect(store.visible()).toBe(false);
    expect(store.consent()?.functional).toBe(false);
  });

  it('asks again after a year or for an unknown format', () => {
    const old = new Date(Date.now() - 400 * 24 * 60 * 60 * 1000);
    localStorage.setItem(
      COOKIE_CONSENT_KEY,
      JSON.stringify({
        version: 1,
        functional: true,
        decidedAt: old.toISOString(),
      }),
    );
    expect(readCookieConsent()).toBeNull();
    localStorage.setItem(COOKIE_CONSENT_KEY, '{"functional":true}');
    expect(readCookieConsent()).toBeNull();
  });
});
