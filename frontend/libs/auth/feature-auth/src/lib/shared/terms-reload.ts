import { DOCUMENT } from '@angular/common';
import { inject, Service } from '@angular/core';
import { SwUpdate } from '@angular/service-worker';
import { APP_PATHS } from '@myapp/shared/util-models';

/** Where the browser goes after the Terms changed (screen 6 shows the warning and removes the marker). */
export const TERMS_CHANGED_URL = `${APP_PATHS.register}?terms=changed`;

/**
 * 409 TERMS_CHANGED: the new Terms text ships with a new app version. Fetches
 * and activates it, then reloads to `/register?terms=changed`. The caller must
 * clear tokens, passwords and codes first. Returns false (and does not reload)
 * when there is no new version or the update failed: no reload loop.
 * Without a service worker (dev server, tests) it reloads at once.
 */
@Service()
export class TermsReload {
  private readonly document = inject(DOCUMENT);
  private readonly sw = inject(SwUpdate, { optional: true });

  /** True when a version is ready (or there is no service worker); `reload` then runs. */
  async prepare(): Promise<boolean> {
    if (!this.sw?.isEnabled) return true;
    try {
      return (
        (await this.sw.checkForUpdate()) && (await this.sw.activateUpdate())
      );
    } catch {
      return false;
    }
  }

  reload(): void {
    this.document.defaultView?.location.replace(TERMS_CHANGED_URL);
  }
}
