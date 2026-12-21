import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { EventLoadError } from '../shared/event-load-error';
import { PhotoDropBack } from '../shared/photo-drop-back';
import { DOCUMENT } from '@angular/common';
import {
  Component,
  computed,
  inject,
  input,
  ViewEncapsulation,
} from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  eventQueryOptions,
  PhotoDropApi,
} from '@fr-tech/photo-drop/data-access';
import { Qr } from '@fr-tech/photo-drop/ui';
import { Logo } from '@fr-tech/shared/ui';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { formatEventDate, shortUrl } from '../shared/format';

/**
 * /app/photo-drop/:eventId/poster (`QrPoster`): A5 portrait, printed with
 * `@media print` (only the poster is printed), fixed light colors.
 */
@Component({
  selector: 'app-photo-drop-poster',
  imports: [
    EventLoadError,
    ZardSkeletonComponent,
    PhotoDropBack,
    TranslocoDirective,
    ZardButtonComponent,
    Qr,
    Logo,
  ],
  templateUrl: './poster-page.html',
  host: { class: 'flex flex-col gap-6' },
  // Global on purpose: printing shows only the poster, not the app shell.
  encapsulation: ViewEncapsulation.None,
  styles: `
    @media print {
      @page {
        size: A5 portrait;
        margin: 0;
      }
      body * {
        visibility: hidden;
      }
      .photo-drop-poster,
      .photo-drop-poster * {
        visibility: visible;
      }
      .photo-drop-poster {
        position: fixed;
        inset: 0;
      }
    }
  `,
})
export class PosterPage {
  private readonly api = inject(PhotoDropApi);
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);

  readonly eventId = input.required<string>();

  protected readonly event = injectQuery(() =>
    eventQueryOptions(this.api, this.eventId()),
  );
  protected readonly base = APP_PATHS.photoDrop;
  protected readonly date = computed(() => {
    const e = this.event.data();
    return e
      ? formatEventDate(e.eventDate, this.transloco.getActiveLang())
      : null;
  });

  protected short(url: string): string {
    return shortUrl(url);
  }

  protected print(): void {
    this.document.defaultView?.print();
  }
}
