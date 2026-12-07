import { computed, Service, signal } from '@angular/core';

import {
  type CookieConsent,
  readCookieConsent,
  writeCookieConsent,
} from './cookie-consent-storage';

/**
 * The cookie banner (CookieBanner in shared/ui-layout): shown until the
 * visitor decides, and again from "Ustawienia cookies" in the footer or on
 * /terms. Accepting enables functional storage; "Tylko niezbędne" refuses it
 * and clears what was stored.
 */
@Service()
export class CookieConsentStore {
  private readonly decision = signal<CookieConsent | null>(readCookieConsent());
  private readonly settingsRequested = signal(false);

  /** The current decision; null until the visitor chooses. */
  readonly consent = computed(() => this.decision());
  /** The banner is on screen. */
  readonly visible = computed(
    () => this.decision() === null || this.settingsRequested(),
  );
  /** The banner shows the categories with switches, not only the buttons. */
  readonly settingsOpen = this.settingsRequested.asReadonly();

  acceptAll(): void {
    this.decide(true);
  }

  acceptNecessaryOnly(): void {
    this.decide(false);
  }

  save(functional: boolean): void {
    this.decide(functional);
  }

  openSettings(): void {
    this.settingsRequested.set(true);
  }

  /** Closes the settings; the banner stays while there is no decision. */
  closeSettings(): void {
    this.settingsRequested.set(false);
  }

  private decide(functional: boolean): void {
    const consent: CookieConsent = {
      functional,
      decidedAt: new Date().toISOString(),
    };
    writeCookieConsent(consent);
    this.decision.set(consent);
    this.settingsRequested.set(false);
  }
}
