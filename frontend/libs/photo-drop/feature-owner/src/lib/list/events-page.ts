import { ZardTableImports } from '@zard/components/table';
import { SkeletonCards, SkeletonList } from '@fr-tech/shared/ui';
import {
  Component,
  computed,
  ElementRef,
  inject,
  input,
  linkedSignal,
  viewChild,
} from '@angular/core';
import { type Params, Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  type EventsFilter,
  eventsQueryOptions,
  parseEventsFilter,
  PhotoDropApi,
} from '@fr-tech/photo-drop/data-access';
import { StatusPill, type PillTone } from '@fr-tech/photo-drop/ui';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectInfiniteQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import type { PhotoDropKey } from '../photo-drop-keys';
import { eventValue, formatEventDate, intlLocale } from '../shared/format';
import type { PhotoEventListItemDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

type EventsView = 'cards' | 'list';

const FILTERS: readonly EventsFilter[] = ['all', 'active', 'ended'];
const VIEWS: readonly EventsView[] = ['cards', 'list'];
const SEARCH_DELAY_MS = 250;

/**
 * /app/photo-drop, scene "events" of the approved mockup (P4/P10/P2): the
 * filter, phrase and view live in `?status=all|active|ended&q=&view=cards|list`,
 * so a refresh and "Wstecz" keep them. The old `closed` and `archived` map to
 * `ended`.
 */
@Component({
  selector: 'app-photo-drop-events',
  imports: [
    SkeletonCards,
    SkeletonList,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
    ZardTableImports,
    StatusPill,
  ],
  templateUrl: './events-page.html',
  host: { class: '@container flex flex-col gap-6' },
})
export class EventsPage {
  private readonly api = inject(PhotoDropApi);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);

  readonly status = input<string | undefined>(undefined);
  readonly q = input<string | undefined>(undefined);
  readonly view = input<string | undefined>(undefined);

  protected readonly filter = computed(() => parseEventsFilter(this.status()));
  protected readonly mode = computed<EventsView>(() =>
    this.view() === 'list' ? 'list' : 'cards',
  );
  /** The phrase sent to the backend: always the one from the URL. */
  protected readonly phrase = computed(() => (this.q() ?? '').trim());
  protected readonly searchText = linkedSignal(() => this.q() ?? '');
  private readonly searchField = viewChild('search', {
    read: ElementRef<HTMLInputElement>,
  });
  private timer: ReturnType<typeof setTimeout> | undefined;

  protected readonly events = injectInfiniteQuery(() =>
    eventsQueryOptions(this.api, this.filter(), this.phrase()),
  );
  protected readonly items = computed<PhotoEventListItemDto[]>(
    () => this.events.data()?.pages.flatMap((p) => p.items) ?? [],
  );
  /** No event at all: the first start with one primary action. */
  protected readonly firstStart = computed(() => {
    const c = this.events.data()?.pages[0]?.counts;
    return (
      !!c &&
      c.active + c.closed + c.archived === 0 &&
      this.phrase() === '' &&
      this.filter() === 'all'
    );
  });

  /** Passed to the event page so that "Wszystkie wydarzenia" brings the list back as it was. */
  protected readonly detailQuery = computed<Params>(() => ({
    status: this.filter(),
    q: this.phrase() || null,
    view: this.mode(),
  }));

  protected readonly filters = FILTERS;
  protected readonly views = VIEWS;
  protected readonly base = APP_PATHS.photoDrop;
  protected readonly newPath = APP_PATHS.photoDropNew;

  protected setFilter(filter: EventsFilter): void {
    this.go({ status: filter });
  }

  protected setView(view: EventsView): void {
    this.go({ view });
  }

  /** "Pokaż wszystkie": the status goes back to all, the phrase stays. */
  protected showAll(): void {
    this.go({ status: 'all' });
  }

  /** "Wyczyść wyszukiwanie": only the phrase changes. */
  protected clearSearch(): void {
    clearTimeout(this.timer);
    this.searchText.set('');
    this.go({ q: null });
    this.searchField()?.nativeElement.focus();
  }

  protected onSearch(event: Event): void {
    const value = eventValue(event);
    this.searchText.set(value);
    clearTimeout(this.timer);
    this.timer = setTimeout(
      () => this.go({ q: value.trim() || null }),
      SEARCH_DELAY_MS,
    );
  }

  protected date(item: PhotoEventListItemDto): string {
    return (
      formatEventDate(item.eventDate, this.transloco.getActiveLang(), false) ??
      this.transloco.translate('photoDrop.list.noDate')
    );
  }

  /** "N zdjęć" in the right Polish plural form. */
  protected photos(item: PhotoEventListItemDto): string {
    const lang = this.transloco.getActiveLang();
    const form = new Intl.PluralRules(intlLocale(lang)).select(item.photos);
    return this.transloco.translate(`photoDrop.list.photosCount.${form}`, {
      count: item.photos,
    });
  }

  protected tagKey(item: PhotoEventListItemDto): PhotoDropKey {
    if (item.status === 'active')
      return item.storageStatus === 'error'
        ? 'photoDrop.list.tag.error'
        : 'photoDrop.list.tag.active';
    return item.status === 'closed'
      ? 'photoDrop.list.tag.ended'
      : 'photoDrop.list.tag.archived';
  }

  protected tone(item: PhotoEventListItemDto): PillTone {
    if (item.status === 'active')
      return item.storageStatus === 'error' ? 'destructive' : 'success';
    return item.status === 'closed' ? 'warning' : 'muted';
  }

  /** Cover through the guest endpoint: only while the event is active. */
  protected cover(item: PhotoEventListItemDto): string | null {
    return item.hasCover && item.status === 'active'
      ? this.api.coverUrl(item.code)
      : null;
  }

  /** Writes the state to the URL; the other parts are kept as they are now. */
  private go(change: Params): void {
    const state: Params = {
      status: this.filter(),
      view: this.mode(),
      q: this.phrase() || null,
      ...change,
    };
    void this.router.navigate([], { queryParams: state, replaceUrl: true });
  }
}
