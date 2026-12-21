import { SkeletonCards } from '@fr-tech/shared/ui';
import {
  Component,
  computed,
  inject,
  linkedSignal,
  input,
  signal,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  eventsQueryOptions,
  parseEventsFilter,
  PhotoDropApi,
  photoDropKeys,
} from '@fr-tech/photo-drop/data-access';
import { StatusPill, type PillTone } from '@fr-tech/photo-drop/ui';
import { SnackbarStore } from '@fr-tech/shared/state';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectInfiniteQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import type { PhotoDropKey } from '../photo-drop-keys';
import { errorKey } from '../shared/errors';
import { eventValue, formatEventDate, formatShort } from '../shared/format';
import { ShareActions } from '../shared/share-actions';
import { TAB, TAB_OFF, TAB_ON } from '../shared/styles';
import type {
  PhotoEventDto,
  PhotoEventListItemDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

const STATUSES: readonly PhotoEventDto['status'][] = [
  'active',
  'closed',
  'archived',
];
const SEARCH_DELAY_MS = 250;

function toStatus(value: string | undefined): PhotoEventDto['status'] {
  return STATUSES.find((s) => s === value) ?? 'active';
}

/** /app/photo-drop (`PhotoEvents*`): tabs with counters, search, cards, empty state. */
@Component({
  selector: 'app-photo-drop-events',
  imports: [
    SkeletonCards,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
    StatusPill,
  ],
  templateUrl: './events-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class EventsPage {
  private readonly api = inject(PhotoDropApi);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  private readonly share = inject(ShareActions);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);

  /** `?status=` keeps the tab after "Wstecz". */
  readonly status = input<string | undefined>(undefined);

  protected readonly tab = linkedSignal<PhotoEventDto['status']>(() =>
    toStatus(this.status()),
  );
  protected readonly searchText = signal('');
  private readonly query = signal('');
  private timer: ReturnType<typeof setTimeout> | undefined;

  protected readonly events = injectInfiniteQuery(() =>
    eventsQueryOptions(this.api, parseEventsFilter(this.tab()), this.query()),
  );
  protected readonly items = computed<PhotoEventListItemDto[]>(
    () => this.events.data()?.pages.flatMap((p) => p.items) ?? [],
  );
  protected readonly counts = computed(
    () => this.events.data()?.pages[0]?.counts ?? null,
  );
  /** No event at all, in any tab: the empty state with 3 steps. */
  protected readonly empty = computed(() => {
    const c = this.counts();
    return (
      c !== null &&
      c.active + c.closed + c.archived === 0 &&
      this.query() === ''
    );
  });

  protected readonly statuses = STATUSES;
  protected readonly base = APP_PATHS.photoDrop;
  protected readonly newPath = APP_PATHS.photoDropNew;
  protected readonly guidePath = APP_PATHS.photoDropClouds;

  protected tabClass(on: boolean): string {
    return `${TAB} ${on ? TAB_ON : TAB_OFF}`;
  }

  protected pick(status: PhotoEventDto['status']): void {
    this.tab.set(status);
    void this.router.navigate([], {
      queryParams: { status: status === 'active' ? null : status },
      replaceUrl: true,
    });
  }

  protected onSearch(event: Event): void {
    const value = eventValue(event);
    this.searchText.set(value);
    clearTimeout(this.timer);
    this.timer = setTimeout(
      () => this.query.set(value.trim()),
      SEARCH_DELAY_MS,
    );
  }

  protected date(item: PhotoEventListItemDto): string {
    return (
      formatEventDate(item.eventDate, this.transloco.getActiveLang()) ??
      this.transloco.translate('photoDrop.list.noDate')
    );
  }

  protected tone(item: PhotoEventListItemDto): PillTone {
    if (item.status === 'active')
      return item.storageStatus === 'error' ? 'destructive' : 'success';
    return item.status === 'closed' ? 'warning' : 'muted';
  }

  protected statusKey(item: PhotoEventListItemDto): PhotoDropKey {
    if (item.status === 'active' && item.storageStatus === 'error')
      return 'photoDrop.status.error';
    return `photoDrop.status.${item.status}`;
  }

  protected note(item: PhotoEventListItemDto): { text: string; warn: boolean } {
    const lang = this.transloco.getActiveLang();
    const t = (key: string, params?: Record<string, string>) =>
      this.transloco.translate(key, params);
    if (item.status === 'active') {
      if (item.storageStatus === 'error')
        return { text: t('photoDrop.list.notes.storageError'), warn: true };
      return item.closesAt
        ? {
            text: t('photoDrop.list.notes.autoClose', {
              date: formatShort(item.closesAt, lang),
            }),
            warn: false,
          }
        : { text: t('photoDrop.list.notes.noClose'), warn: false };
    }
    if (item.status === 'closed') {
      return {
        text: t('photoDrop.list.notes.closed', {
          date: formatShort(item.closedAt, lang),
        }),
        warn: true,
      };
    }
    return { text: t('photoDrop.list.notes.archived'), warn: false };
  }

  /** Cover through the guest endpoint: only while the event is active. */
  protected cover(item: PhotoEventListItemDto): string | null {
    return item.hasCover && item.status === 'active'
      ? this.api.coverUrl(item.code)
      : null;
  }

  protected copy(item: PhotoEventListItemDto): void {
    void this.share.copy(item.guestUrl);
  }

  protected async restore(item: PhotoEventListItemDto): Promise<void> {
    try {
      await this.api.restore(item.id);
      this.snackbar.success(
        this.transloco.translate('photoDrop.detail.restoredToast'),
      );
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    }
  }
}
