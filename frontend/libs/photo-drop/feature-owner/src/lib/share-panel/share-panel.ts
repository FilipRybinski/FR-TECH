import { Component, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Qr } from '@fr-tech/photo-drop/ui';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import { ShareActions } from '../shared/share-actions';

const COPIED_MS = 2000;

/** QR code, link and share actions of an event (`EventCreate` step 4, `EventDetail`). */
@Component({
  selector: 'app-share-panel',
  imports: [RouterLink, TranslocoDirective, ZardButtonComponent, Qr],
  templateUrl: './share-panel.html',
  host: { class: 'flex flex-col gap-4' },
})
export class SharePanel {
  private readonly actions = inject(ShareActions);

  readonly eventId = input.required<string>();
  readonly name = input.required<string>();
  readonly url = input.required<string>();
  /** Closed or archived: the code is greyed out and actions hidden. */
  readonly active = input(true);
  /** Bigger layout of the wizard's last step. */
  readonly large = input(false);

  protected readonly copied = signal(false);
  protected readonly base = APP_PATHS.photoDrop;

  protected selectAll(event: Event): void {
    if (event.target instanceof HTMLInputElement) event.target.select();
  }

  protected async copy(): Promise<void> {
    if (await this.actions.copy(this.url())) {
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), COPIED_MS);
    }
  }

  protected png(): Promise<void> {
    return this.actions.downloadPng(this.url(), this.name());
  }

  protected svg(): void {
    this.actions.downloadSvg(this.url(), this.name());
  }

  protected share(): Promise<void> {
    return this.actions.share(this.url(), this.name());
  }
}
