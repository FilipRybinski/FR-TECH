import { NgTemplateOutlet } from '@angular/common';
import { SkeletonList, SkeletonPage } from '@fr-tech/shared/ui';
import { PhotoDropBack } from '../shared/photo-drop-back';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Component, computed, inject, input, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  cloudUrl,
  eventQueryOptions,
  PhotoDropApi,
  photoDropKeys,
  statsQueryOptions,
} from '@fr-tech/photo-drop/data-access';
import { StatusPill, TestSteps } from '@fr-tech/photo-drop/ui';
import { formatBytes } from '@fr-tech/photo-drop/util-upload';
import { SnackbarStore } from '@fr-tech/shared/state';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardDialogImports } from '@zard/components/dialog';
import { ZardInputComponent } from '@zard/components/input';

import type { PhotoDropKey } from '../photo-drop-keys';
import { ConnectionTestRunner } from '../shared/connection-test';
import { errorKey } from '../shared/errors';
import { listQueryParams } from '../shared/list-query';
import {
  eventValue,
  formatDateTime,
  formatShort,
  intlLocale,
} from '../shared/format';
import { CARD, CHOICE, CHOICE_OFF, CHOICE_ON } from '../shared/styles';
import { EventLoadError } from '../shared/event-load-error';
import { EndReminderRow } from '../end-reminder/end-reminder-row';
import { EventHero } from './event-hero';
import { PhotoGallery } from './gallery/photo-gallery';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

/**
 * /app/photo-drop/:eventId (`EventDetail*`, § 3.3): header and actions by
 * status, banners, the photo gallery, sharing, stats, rules, the cloud
 * connection card with the test, top guests, delete.
 */
@Component({
  selector: 'app-photo-drop-detail',
  imports: [
    NgTemplateOutlet,
    SkeletonList,
    SkeletonPage,
    PhotoDropBack,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
    ZardDialogImports,
    StatusPill,
    TestSteps,
    EndReminderRow,
    EventHero,
    EventLoadError,
    PhotoGallery,
  ],
  providers: [ConnectionTestRunner],
  templateUrl: './event-detail-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class EventDetailPage {
  private readonly api = inject(PhotoDropApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);
  protected readonly runner = inject(ConnectionTestRunner);

  readonly eventId = input.required<string>();
  /** The list's `?status=&q=&view=`, passed by the list so that "Wszystkie wydarzenia" restores it. */
  readonly status = input<string | undefined>(undefined);
  readonly q = input<string | undefined>(undefined);
  readonly view = input<string | undefined>(undefined);

  protected readonly event = injectQuery(() =>
    eventQueryOptions(this.api, this.eventId()),
  );
  protected readonly stats = injectQuery(() =>
    statsQueryOptions(this.api, this.eventId()),
  );
  protected readonly closeOpen = signal(false);
  protected readonly closeArchive = signal(false);
  protected readonly deleteOpen = signal(false);
  protected readonly deleteName = signal('');
  protected readonly busy = signal(false);
  protected readonly galleryView = signal<
    'ready' | 'loading' | 'error' | 'empty'
  >('loading');

  protected readonly card = CARD;
  protected readonly base = APP_PATHS.photoDrop;
  protected readonly guidePath = APP_PATHS.photoDropClouds;

  protected readonly lang = computed(() => this.transloco.getActiveLang());
  protected readonly listQuery = computed(() =>
    listQueryParams(this.status(), this.q(), this.view()),
  );

  constructor() {
    // Old `#share` links lead to the guest link page.
    this.route.fragment.pipe(takeUntilDestroyed()).subscribe((fragment) => {
      if (fragment === 'share')
        void this.router.navigate([this.base, this.eventId(), 'share'], {
          queryParamsHandling: 'preserve',
          replaceUrl: true,
        });
    });
  }

  protected choice(on: boolean): string {
    return `${CHOICE} ${on ? CHOICE_ON : CHOICE_OFF}`;
  }

  protected value(event: Event): string {
    return eventValue(event);
  }

  protected short(iso: string | null): string {
    return formatShort(iso, this.lang());
  }

  protected full(iso: string | null): string {
    return formatDateTime(iso, this.lang());
  }

  protected bytes(n: number): string {
    return formatBytes(n, intlLocale(this.lang()));
  }

  /** Folder link only for `https://drive.google.com/...`, otherwise no button. */
  protected folderLink(e: PhotoEventDto): string | null {
    return cloudUrl(e.storage?.folder?.webUrl);
  }

  protected connStatus(e: PhotoEventDto): PhotoDropKey {
    if (!e.storage || e.storage.status === 'ended')
      return 'photoDrop.detail.connEnded';
    return e.storage.status === 'error'
      ? 'photoDrop.detail.connError'
      : 'photoDrop.detail.connOk';
  }

  protected expiry(e: PhotoEventDto): string {
    if (e.storage?.status === 'ended' || e.status !== 'active') {
      return this.transloco.translate('photoDrop.detail.expiresEnded', {
        date: this.short(e.closedAt),
      });
    }
    return e.closesAt
      ? this.transloco.translate('photoDrop.detail.expiresAuto', {
          date: this.short(e.closesAt),
        })
      : this.transloco.translate('photoDrop.detail.expiresManual');
  }

  protected closeRule(e: PhotoEventDto): string {
    if (e.status !== 'active')
      return this.transloco.translate('photoDrop.detail.ruleClosed', {
        date: this.short(e.closedAt),
      });
    return e.closesAt
      ? this.transloco.translate('photoDrop.detail.ruleCloseAuto', {
          date: this.short(e.closesAt),
        })
      : this.transloco.translate('photoDrop.detail.ruleCloseManual');
  }

  protected nameRule(e: PhotoEventDto): PhotoDropKey {
    switch (e.rules.guestNameMode) {
      case 'required':
        return 'photoDrop.wizard.rules.nameRequired';
      case 'none':
        return 'photoDrop.wizard.rules.nameNone';
      default:
        return 'photoDrop.wizard.rules.nameOptional';
    }
  }

  protected initials(name: string | null): string {
    if (!name) return '?';
    return name
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((part) => part[0]?.toUpperCase() ?? '')
      .join('');
  }

  // ---- actions

  protected async test(): Promise<void> {
    try {
      const result = await this.runner.run({
        kind: 'event',
        id: this.eventId(),
      });
      if (result.ok)
        this.snackbar.success(
          this.transloco.translate('photoDrop.detail.testOk'),
        );
      else
        this.snackbar.error(
          this.transloco.translate('photoDrop.detail.testFail'),
        );
      void this.queryClient.invalidateQueries({
        queryKey: photoDropKeys.event(this.eventId()),
      });
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    }
  }

  protected async close(): Promise<void> {
    const archive = this.closeArchive();
    await this.run(
      () => this.api.close(this.eventId(), archive),
      archive
        ? 'photoDrop.detail.archivedToast'
        : 'photoDrop.detail.closedToast',
    );
    this.closeOpen.set(false);
  }

  protected archive(): Promise<void> {
    return this.run(
      () => this.api.archive(this.eventId()),
      'photoDrop.detail.archivedToast',
    );
  }

  protected restore(): Promise<void> {
    return this.run(
      () => this.api.restore(this.eventId()),
      'photoDrop.detail.restoredToast',
    );
  }

  protected async deleteEvent(): Promise<void> {
    const e = this.event.data();
    if (!e || this.deleteName().trim() !== e.name.trim()) return;
    this.busy.set(true);
    try {
      await this.api.deleteEvent(e.id);
      this.deleteOpen.set(false);
      this.snackbar.success(
        this.transloco.translate('photoDrop.detail.deleted'),
      );
      this.queryClient.removeQueries({ queryKey: photoDropKeys.event(e.id) });
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      await this.router.navigateByUrl(this.base);
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    } finally {
      this.busy.set(false);
    }
  }

  private async run(
    action: () => Promise<PhotoEventDto>,
    toast: PhotoDropKey,
    text?: PhotoDropKey,
  ): Promise<void> {
    this.busy.set(true);
    try {
      const updated = await action();
      this.queryClient.setQueryData(photoDropKeys.event(updated.id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.snackbar.success(
        this.transloco.translate(toast),
        text ? this.transloco.translate(text) : '',
      );
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    } finally {
      this.busy.set(false);
    }
  }
}
