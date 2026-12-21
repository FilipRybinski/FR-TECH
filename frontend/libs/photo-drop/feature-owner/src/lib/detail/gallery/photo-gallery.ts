import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { ZardTableImports } from '@zard/components/table';
import {
  Component,
  computed,
  effect,
  type ElementRef,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  cloudUrl,
  PhotoDropApi,
  uploadsQueryOptions,
} from '@fr-tech/photo-drop/data-access';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';
import { injectInfiniteQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { type GalleryPhoto, toGalleryPhoto } from './gallery-photo';

type PhotoLayout = 'grid' | 'list';
const LAYOUTS: readonly PhotoLayout[] = ['grid', 'list'];
const LOAD_MARGIN = '300px';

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

  readonly event = input.required<PhotoEventDto>();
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
      ? 'grid-cols-3 @3xl:grid-cols-5 @[950px]:grid-cols-6'
      : 'grid-cols-2 @3xl:grid-cols-3',
  );

  private readonly sentinel = viewChild<ElementRef<HTMLElement>>('sentinel');

  constructor() {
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

  protected thumbnail(photo: GalleryPhoto): string {
    return this.api.thumbnailUrl(this.event().id, photo.id);
  }
}
