import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { cloudUrl } from '@fr-tech/photo-drop/data-access';
import { ZardButtonComponent } from '@zard/components/button';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

import { HINT } from '../shared/styles';

/** What the drive section shows and offers, by the state of the collection. */
export type DriveState = 'ok' | 'lost' | 'ended';

/** The state of the connection: lost (error), ended (closed or token removed) or fine. */
export function driveState(event: PhotoEventDto): DriveState {
  if (!event.storage || event.storage.status === 'ended') return 'ended';
  return event.storage.status === 'error' ? 'lost' : 'ok';
}

/** "Dysk i folder" of the edit page: status, account, current and previous folder, one main action. */
@Component({
  selector: 'app-drive-section',
  imports: [RouterLink, TranslocoDirective, ZardButtonComponent],
  template: `
    <ng-container *transloco="let t">
      @let e = event();
      <div class="flex flex-col gap-4">
        <div class="flex flex-wrap items-center gap-2">
          <span
            class="inline-flex min-h-6 items-center rounded-full border px-2.5 text-xs font-semibold"
            [class]="
              state() === 'ok'
                ? 'border-success/40 bg-success/10'
                : state() === 'lost'
                  ? 'border-destructive/40 bg-destructive/10'
                  : 'border-border bg-muted'
            "
            >{{ t('photoDrop.edit.drive.status.' + state()) }}</span
          >
          @if (e.storage; as s) {
            <span class="text-sm text-muted-foreground"
              >{{ t('photoDrop.edit.drive.provider') }} ·
              <span class="[overflow-wrap:anywhere]">{{
                s.accountEmail
              }}</span></span
            >
          }
        </div>

        @if (state() === 'lost') {
          <p
            role="alert"
            class="m-0 rounded-xl border border-destructive/40 bg-destructive/10 p-3 text-sm"
          >
            <strong class="block">{{
              t('photoDrop.edit.drive.lostTitle')
            }}</strong>
            {{ t('photoDrop.edit.drive.lostText') }}
          </p>
        } @else if (state() === 'ended') {
          <p class="m-0 text-sm text-muted-foreground">
            {{ t('photoDrop.edit.drive.endedText') }}
          </p>
        }

        @if (e.storage; as s) {
          <dl class="m-0 grid gap-3 text-sm @[520px]:grid-cols-2">
            <div class="flex min-w-0 flex-col gap-0.5">
              <dt class="text-xs text-muted-foreground">
                {{ t('photoDrop.edit.drive.current') }}
              </dt>
              <dd class="m-0 font-medium [overflow-wrap:anywhere]">
                {{ s.folder.name }}
              </dd>
              <dd class="m-0 text-muted-foreground">
                {{
                  t(
                    state() === 'ok'
                      ? 'photoDrop.edit.drive.inGallery'
                      : 'photoDrop.edit.drive.inFolder',
                    { count: e.stats.photos }
                  )
                }}
              </dd>
              @if (state() === 'ok' && currentLink(); as href) {
                <dd class="m-0">
                  <a
                    [href]="href"
                    target="_blank"
                    rel="noopener noreferrer"
                    class="inline-flex min-h-11 items-center text-sm font-medium underline"
                    >{{ t('photoDrop.edit.drive.openFolder') }}</a
                  >
                </dd>
              }
            </div>
            @if (s.previousFolder; as prev) {
              <div class="flex min-w-0 flex-col gap-0.5">
                <dt class="text-xs text-muted-foreground">
                  {{ t('photoDrop.edit.drive.previous') }}
                </dt>
                <dd class="m-0 font-medium [overflow-wrap:anywhere]">
                  {{ prev.name }}
                </dd>
                <dd class="m-0 text-muted-foreground">
                  {{
                    t('photoDrop.edit.drive.previousText', {
                      count: prev.photos,
                    })
                  }}
                </dd>
                @if (previousLink(); as href) {
                  <dd class="m-0">
                    <a
                      [href]="href"
                      target="_blank"
                      rel="noopener noreferrer"
                      class="inline-flex min-h-11 items-center text-sm font-medium underline"
                      >{{ t('photoDrop.edit.drive.openPrevious') }}</a
                    >
                  </dd>
                }
              </div>
            }
          </dl>
        }

        @if (state() === 'ok') {
          <p [class]="hint">{{ t('photoDrop.edit.drive.changeNote') }}</p>
        }
        <div>
          <a
            z-button
            class="min-h-11"
            [zType]="state() === 'ok' ? 'outline' : 'default'"
            [routerLink]="connectLink()"
            >{{ t('photoDrop.edit.drive.action.' + state()) }}</a
          >
        </div>
      </div>
    </ng-container>
  `,
  host: { class: 'block' },
})
export class DriveSection {
  readonly event = input.required<PhotoEventDto>();
  readonly connectLink = input.required<readonly string[]>();

  protected readonly hint = HINT;
  protected readonly state = computed(() => driveState(this.event()));
  protected readonly currentLink = computed(() =>
    cloudUrl(this.event().storage?.folder.webUrl),
  );
  protected readonly previousLink = computed(() =>
    cloudUrl(this.event().storage?.previousFolder?.webUrl),
  );
}
