import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { ZardTableImports } from '@zard/components/table';
import {
  Component,
  computed,
  afterNextRender,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { APP_PATHS } from '@fr-tech/shared/util-models';

import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  cloudUrl,
  PhotoDropApi,
  photoDropKeys,
  uploadsQueryOptions,
} from '@fr-tech/photo-drop/data-access';
import { SnackbarStore } from '@fr-tech/shared/state';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';
import { injectInfiniteQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { errorKey } from '../../shared/errors';
import { DeletePhotosDialog } from './delete-photos-dialog';
import { type GalleryPhoto, toGalleryPhoto } from './gallery-photo';
import { PhotoPick } from './photo-pick';
import { PhotoViewer } from './photo-viewer';
import { SelectionBar } from './selection-bar';

type PhotoLayout = 'grid' | 'list';
const LAYOUTS: readonly PhotoLayout[] = ['grid', 'list'];
const LOAD_MARGIN = '300px';
/** The API deletes 1..100 ids per call. */
const DELETE_BATCH = 100;

/** Outcome of the last bulk delete. */
interface DeleteResult {
  readonly done: number;
  readonly total: number;
}

/**
 * Scene "gallery" of the mockup: the owner's private gallery of an active
 * event (grid, dense grid, list; loading, error and empty states; the full
 * list by cursor, 24 per page, with "Pokaż więcej" and loading on scroll).
 * File names come from guests: they are only ever interpolated as text.
 */
@Component({
  selector: 'app-photo-gallery',
  imports: [
    RouterLink,
    DeletePhotosDialog,
    PhotoPick,
    PhotoViewer,
    SelectionBar,
    ZardButtonComponent,
    ZardSkeletonComponent,
    ZardTableImports,
    TranslocoDirective,
  ],
  templateUrl: './photo-gallery.html',
  host: { class: '@container flex flex-col gap-4' },
})
export class PhotoGallery {
  private readonly api = inject(PhotoDropApi);
  private readonly transloco = inject(TranslocoService);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);
  private readonly injector = inject(Injector);

  readonly event = input.required<PhotoEventDto>();
  protected readonly base = APP_PATHS.photoDrop;
  /** Number of photos in the heading "Zdjęcia gości (N)". */
  readonly total = input.required<number>();

  protected readonly active = computed(() => this.event().status === 'active');
  protected readonly uploads = injectInfiniteQuery(() => ({
    ...uploadsQueryOptions(this.api, this.event().id),
    enabled: this.active(),
  }));
  protected readonly photos = computed<GalleryPhoto[]>(() => {
    const lang = this.transloco.getActiveLang();
    return (this.uploads.data()?.pages ?? [])
      .flatMap((page) => page.items)
      .filter((u) => u.status === 'done')
      .map((u) => toGalleryPhoto(u, lang));
  });
  /** What the list shows now; the event page uses it to keep the hero compact without photos. */
  readonly view = output<'ready' | 'loading' | 'error' | 'empty'>();
  private readonly viewState = computed<
    'ready' | 'loading' | 'error' | 'empty'
  >(() => {
    if (!this.active()) return 'ready';
    if (this.uploads.isPending()) return 'loading';
    if (this.photos().length > 0) return 'ready';
    return this.uploads.isError() ? 'error' : 'empty';
  });
  protected readonly count = computed(() =>
    Math.max(this.total(), this.photos().length),
  );
  protected readonly folderLink = computed(() =>
    cloudUrl(this.event().storage?.folder?.webUrl),
  );

  protected readonly layouts = LAYOUTS;
  protected readonly layout = signal<PhotoLayout>('grid');
  protected readonly dense = signal(false);
  protected readonly placeholders = [0, 1, 2, 3, 4, 5];
  protected readonly gridClass = computed(() =>
    this.dense()
      ? 'grid-cols-3 @[400px]:grid-cols-5 @[880px]:grid-cols-6'
      : 'grid-cols-2 @[400px]:grid-cols-3',
  );

  // Selection (F4)
  protected readonly selecting = signal(false);
  protected readonly selected = signal<ReadonlySet<string>>(new Set());
  protected readonly confirming = signal(false);
  protected readonly deleting = signal(false);
  protected readonly result = signal<DeleteResult | null>(null);
  protected readonly partial = computed(() => {
    const r = this.result();
    return r !== null && r.done < r.total;
  });

  // Viewer (F5)
  private readonly viewedId = signal<string | null>(null);
  private opener: HTMLElement | null = null;
  /** Number of photos when "Dalej" asked for the next page: advance once more arrive. */
  private readonly advanceFrom = signal<number | null>(null);
  protected readonly viewedIndex = computed(() => {
    const id = this.viewedId();
    return id === null ? -1 : this.photos().findIndex((p) => p.id === id);
  });
  protected readonly viewed = computed(
    () => this.photos()[this.viewedIndex()] ?? null,
  );

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly sentinel = viewChild<ElementRef<HTMLElement>>('sentinel');

  constructor() {
    effect(() => this.view.emit(this.viewState()));
    // "Dalej" on the last loaded photo: show the first photo of the next page.
    effect(() => {
      const from = this.advanceFrom();
      const next = from === null ? undefined : this.photos()[from];
      if (next) {
        this.advanceFrom.set(null);
        this.viewedId.set(next.id);
      }
    });
    // Loads the next page when the end of the list scrolls into view. The
    // observer is made again after every page, so a short page does not stop it.
    effect((onCleanup) => {
      const target = this.sentinel()?.nativeElement;
      this.photos();
      if (!target || typeof IntersectionObserver === 'undefined') return;
      const observer = new IntersectionObserver(
        (entries) => {
          if (entries.some((e) => e.isIntersecting)) this.loadMore();
        },
        { rootMargin: LOAD_MARGIN },
      );
      observer.observe(target);
      onCleanup(() => observer.disconnect());
    });
  }

  protected setLayout(layout: PhotoLayout): void {
    this.layout.set(layout);
  }

  protected loadMore(): void {
    if (
      this.uploads.hasNextPage() &&
      !this.uploads.isFetchingNextPage() &&
      !this.uploads.isFetchNextPageError()
    )
      void this.uploads.fetchNextPage();
  }

  protected toggleSelecting(): void {
    this.selecting.update((on) => !on);
    this.selected.set(new Set());
    this.result.set(null);
  }

  protected isSelected(id: string): boolean {
    return this.selected().has(id);
  }

  protected toggle(id: string): void {
    this.result.set(null);
    this.selected.update((set) => {
      const next = new Set(set);
      if (!next.delete(id)) next.add(id);
      return next;
    });
  }

  protected selectVisible(): void {
    this.result.set(null);
    this.selected.set(new Set(this.photos().map((p) => p.id)));
  }

  protected clearSelection(): void {
    this.selected.set(new Set());
  }

  protected askDelete(): void {
    if (this.selected().size > 0) this.confirming.set(true);
  }

  protected cancelDelete(): void {
    if (!this.deleting()) this.confirming.set(false);
  }

  /** Deletes the selected photos (100 per call). The ones that failed stay selected. */
  protected async confirmDelete(): Promise<void> {
    if (this.deleting()) return;
    const ids = [...this.selected()];
    const gone = new Set<string>();
    this.deleting.set(true);
    try {
      for (let i = 0; i < ids.length; i += DELETE_BATCH) {
        const outcome = await this.api.deleteUploads(
          this.event().id,
          ids.slice(i, i + DELETE_BATCH),
        );
        for (const id of outcome.deleted) gone.add(id);
        // Already missing in the cloud: nothing left to delete.
        for (const f of outcome.failed)
          if (f.code === 'notFound') gone.add(f.id);
      }
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    } finally {
      this.selected.update(
        (set) => new Set([...set].filter((id) => !gone.has(id))),
      );
      this.deleting.set(false);
      this.confirming.set(false);
      if (gone.size > 0) {
        this.result.set({ done: gone.size, total: ids.length });
        void this.queryClient.invalidateQueries({
          queryKey: photoDropKeys.event(this.event().id),
        });
      }
    }
  }

  protected open(id: string, event: Event): void {
    // In selection mode the whole tile (click, tap, Space) only toggles the selection.
    if (this.selecting()) {
      this.toggle(id);
      return;
    }
    this.opener =
      event.currentTarget instanceof HTMLElement ? event.currentTarget : null;
    this.viewedId.set(id);
  }

  protected closeViewer(): void {
    const id = this.viewedId();
    if (id === null) return;
    this.viewedId.set(null);
    this.advanceFrom.set(null);
    // The dialog is removed from the page: the focus goes back to the tile
    // that opened it (or the tile of the last seen photo, or the heading).
    afterNextRender(
      () => {
        const host: HTMLElement = this.host.nativeElement;
        const opener = this.opener?.isConnected ? this.opener : null;
        const target =
          opener ??
          Array.from(
            host.querySelectorAll<HTMLElement>('[data-photo-id]'),
          ).find((e) => e.dataset['photoId'] === id) ??
          document.getElementById('title');
        target?.focus();
        this.opener = null;
      },
      { injector: this.injector },
    );
  }

  protected showPrevious(): void {
    const prev = this.photos()[this.viewedIndex() - 1];
    if (prev) this.viewedId.set(prev.id);
  }

  protected showNext(): void {
    const index = this.viewedIndex();
    const next = this.photos()[index + 1];
    if (next) {
      this.viewedId.set(next.id);
    } else if (
      this.uploads.hasNextPage() &&
      !this.uploads.isFetchingNextPage()
    ) {
      this.advanceFrom.set(this.photos().length);
      void this.uploads.fetchNextPage().then((r) => {
        if (r.isError) this.advanceFrom.set(null);
      });
    }
  }

  protected preview(photo: GalleryPhoto): string {
    return this.api.previewUrl(this.event().id, photo.id);
  }

  protected thumbnail(photo: GalleryPhoto): string {
    return this.api.thumbnailUrl(this.event().id, photo.id);
  }
}
