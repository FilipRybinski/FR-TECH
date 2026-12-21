import {
  afterNextRender,
  Component,
  computed,
  type ElementRef,
  inject,
  input,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { cloudUrl, PhotoDropApi } from '@fr-tech/photo-drop/data-access';
import { type PillTone, StatusPill } from '@fr-tech/photo-drop/ui';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';
import { ZardButtonComponent } from '@zard/components/button';

import type { PhotoDropKey } from '../photo-drop-keys';
import { formatEventDate } from '../shared/format';

/**
 * Top of the event page (the mockup's "hero"): cover, status tag, the h1 that
 * takes the focus after navigation, the date, "Link dla gości" (an active event
 * only) and the folder button (only for a valid `https://drive.google.com` link).
 */
@Component({
  selector: 'app-event-hero',
  imports: [RouterLink, TranslocoDirective, ZardButtonComponent, StatusPill],
  template: `
    <ng-container *transloco="let t">
      <section
        class="flex flex-col overflow-hidden rounded-[14px] border border-border bg-card shadow-card"
      >
        @if (cover(); as src) {
          <div class="relative">
            <img
              [src]="src"
              alt=""
              class="aspect-[16/6] min-h-56 w-full bg-accent object-cover"
            />
            <div
              class="absolute inset-0 flex min-w-0 flex-col items-start justify-end gap-3 bg-gradient-to-t from-black/85 via-black/55 to-black/10 p-4 text-white sm:bg-gradient-to-r sm:from-black/90 sm:via-black/60 sm:to-black/5 sm:p-6"
            >
              <app-status-pill [label]="t(statusKey())" [tone]="tone()" />
              <h1
                #title
                tabindex="-1"
                class="m-0 max-w-[41rem] font-heading text-2xl leading-tight font-bold tracking-[-0.02em] [overflow-wrap:anywhere] outline-none sm:text-[1.875rem]"
              >
                {{ event().name }}
              </h1>
              @if (date(); as d) {
                <p class="m-0 text-sm text-white/90">{{ d }}</p>
              }
              @if (event().status === 'active') {
                <div class="flex flex-wrap gap-2">
                  <a
                    z-button
                    class="min-h-11"
                    [routerLink]="[base, event().id, 'share']"
                    queryParamsHandling="preserve"
                    >{{ t('photoDrop.gallery.guestLink') }}</a
                  >
                  @if (folderLink(); as url) {
                    <a
                      z-button
                      zType="outline"
                      class="min-h-11 border-[#a0aeca] bg-[#18233a] text-[#eaf0fa] hover:bg-[#bfd3ff] hover:text-[#17274f]"
                      [href]="url"
                      target="_blank"
                      rel="noopener"
                      >{{ t('photoDrop.gallery.openFolder') }}</a
                    >
                  }
                </div>
              }
            </div>
          </div>
        }
        <div class="flex min-w-0 flex-col items-start gap-3 p-5 sm:p-6">
          @if (!cover()) {
            <app-status-pill [label]="t(statusKey())" [tone]="tone()" />
          }
          <div class="flex min-w-0 flex-col gap-1">
            @if (!cover()) {
              <h1
                #title
                tabindex="-1"
                class="m-0 font-heading text-[1.875rem] leading-tight font-bold tracking-[-0.02em] [overflow-wrap:anywhere] outline-none"
              >
                {{ event().name }}
              </h1>
              @if (date(); as d) {
                <p class="m-0 text-sm text-muted-foreground">{{ d }}</p>
              }
            }
            @if (folderPath(); as path) {
              <p
                class="m-0 text-sm [overflow-wrap:anywhere] text-muted-foreground"
              >
                {{ t('photoDrop.detail.folder', { path }) }}
              </p>
            }
          </div>
          @if (!cover() && event().status === 'active') {
            <div class="flex flex-wrap gap-2">
              <a
                z-button
                class="min-h-11"
                [routerLink]="[base, event().id, 'share']"
                queryParamsHandling="preserve"
                >{{ t('photoDrop.gallery.guestLink') }}</a
              >
              @if (folderLink(); as url) {
                <a
                  z-button
                  zType="outline"
                  class="min-h-11"
                  [href]="url"
                  target="_blank"
                  rel="noopener"
                  >{{ t('photoDrop.gallery.openFolder') }}</a
                >
              }
            </div>
          }
        </div>
      </section>
    </ng-container>
  `,
  host: { class: 'block' },
})
export class EventHero {
  private readonly api = inject(PhotoDropApi);
  private readonly transloco = inject(TranslocoService);

  readonly event = input.required<PhotoEventDto>();
  /** Compact panel without the cover (the photo list is loading, failed or empty), as in the mockup. */
  readonly compact = input(false);
  protected readonly base = APP_PATHS.photoDrop;

  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  protected readonly cover = computed(() => {
    const e = this.event();
    return e.hasCover && e.status === 'active' && !this.compact()
      ? this.api.coverUrl(e.code)
      : null;
  });
  protected readonly folderLink = computed(() =>
    cloudUrl(this.event().storage?.folder?.webUrl),
  );
  protected readonly date = computed(() =>
    formatEventDate(this.event().eventDate, this.transloco.getActiveLang()),
  );
  protected readonly folderPath = computed(() => {
    const storage = this.event().storage;
    return storage
      ? `${this.transloco.translate(`photoDrop.folderRoot.${storage.provider}`)} › ${storage.folder.name}`
      : null;
  });
  protected readonly tone = computed<PillTone>(() => {
    const e = this.event();
    if (e.status === 'active')
      return e.storage?.status === 'error' ? 'destructive' : 'success';
    return e.status === 'closed' ? 'warning' : 'muted';
  });
  protected readonly statusKey = computed<PhotoDropKey>(() => {
    const e = this.event();
    return e.status === 'active' && e.storage?.status === 'error'
      ? 'photoDrop.status.error'
      : `photoDrop.status.${e.status}`;
  });

  constructor() {
    afterNextRender(() => this.title()?.nativeElement.focus());
  }
}
