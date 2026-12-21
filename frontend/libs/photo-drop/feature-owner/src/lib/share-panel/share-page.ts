import {
  afterNextRender,
  Component,
  computed,
  type ElementRef,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  eventQueryOptions,
  PhotoDropApi,
  photoDropKeys,
} from '@fr-tech/photo-drop/data-access';
import { Qr, StatusPill } from '@fr-tech/photo-drop/ui';
import { SkeletonPage } from '@fr-tech/shared/ui';
import { SnackbarStore } from '@fr-tech/shared/state';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardDialogImports } from '@zard/components/dialog';

import { EventLoadError } from '../shared/event-load-error';
import { errorKey } from '../shared/errors';
import { formatLongDateTime } from '../shared/format';
import { listQueryParams } from '../shared/list-query';
import { PhotoDropBack } from '../shared/photo-drop-back';
import { ShareActions } from '../shared/share-actions';
import { CARD } from '../shared/styles';

const COPIED_MS = 2000;

/**
 * /app/photo-drop/:eventId/share: the guest link of an event (the mockup's
 * "Link dla gości"): QR, link, copy, downloads, poster, a new link with a
 * confirmation and who can see what.
 */
@Component({
  selector: 'app-photo-drop-share',
  imports: [
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    ZardDialogImports,
    PhotoDropBack,
    EventLoadError,
    SkeletonPage,
    StatusPill,
    Qr,
  ],
  templateUrl: './share-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class SharePage {
  private readonly api = inject(PhotoDropApi);
  private readonly actions = inject(ShareActions);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);

  readonly eventId = input.required<string>();
  /** The list's `?status=&q=&view=`, kept for the way back. */
  readonly status = input<string | undefined>(undefined);
  readonly q = input<string | undefined>(undefined);
  readonly view = input<string | undefined>(undefined);

  protected readonly event = injectQuery(() =>
    eventQueryOptions(this.api, this.eventId()),
  );
  protected readonly card = CARD;
  protected readonly base = APP_PATHS.photoDrop;
  protected readonly copied = signal(false);
  protected readonly rotateOpen = signal(false);
  protected readonly busy = signal(false);
  protected readonly listQuery = computed(() =>
    listQueryParams(this.status(), this.q(), this.view()),
  );

  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  constructor() {
    afterNextRender(() => this.title()?.nativeElement.focus());
  }

  /** "PIN włączony · termin 13 paź 2026, 21:00". */
  protected meta(pin: boolean, closesAt: string | null): string {
    const lang = this.transloco.getActiveLang();
    const parts = [
      this.transloco.translate(
        pin ? 'photoDrop.share.page.pinOn' : 'photoDrop.share.page.pinOff',
      ),
      closesAt
        ? this.transloco.translate('photoDrop.share.page.closesAt', {
            date: formatLongDateTime(closesAt, lang),
          })
        : this.transloco.translate('photoDrop.share.page.closesManual'),
    ];
    return parts.join(' · ');
  }

  protected selectAll(event: Event): void {
    if (event.target instanceof HTMLInputElement) event.target.select();
  }

  protected async copy(url: string): Promise<void> {
    if (await this.actions.copy(url)) {
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), COPIED_MS);
    }
  }

  protected png(url: string, name: string): Promise<void> {
    return this.actions.downloadPng(url, name);
  }

  protected svg(url: string, name: string): void {
    this.actions.downloadSvg(url, name);
  }

  protected share(url: string, name: string): Promise<void> {
    return this.actions.share(url, name);
  }

  protected async rotate(): Promise<void> {
    this.busy.set(true);
    try {
      const updated = await this.api.rotateCode(this.eventId());
      this.queryClient.setQueryData(photoDropKeys.event(updated.id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.rotateOpen.set(false);
      this.snackbar.success(
        this.transloco.translate('photoDrop.share.rotated'),
        this.transloco.translate('photoDrop.share.rotatedText'),
      );
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    } finally {
      this.busy.set(false);
    }
  }
}
