import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  type ElementRef,
  input,
  output,
  viewChild,
} from '@angular/core';
import type { Params } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import { PhotoDropBack } from './photo-drop-back';

/** 403/404 of the event: the owner has no access to it (or it does not exist), and we say no more. */
export function isAccessDenied(error: unknown): boolean {
  return (
    error instanceof HttpErrorResponse &&
    (error.status === 403 || error.status === 404)
  );
}

/**
 * Failed load of an event: "Nie masz dostępu do tego widoku" with a way back
 * for 403/404 (no event data), a retry for anything else.
 */
@Component({
  selector: 'app-event-load-error',
  imports: [TranslocoDirective, ZardButtonComponent, PhotoDropBack],
  template: `
    <ng-container *transloco="let t">
      <app-photo-drop-back
        [destination]="base"
        [label]="t('photoDrop.gallery.allEvents')"
        [query]="listQuery()"
      />
      <section
        class="flex min-h-[195px] flex-col items-start justify-center gap-3 rounded-[14px] border border-border bg-card p-[clamp(14px,2.4cqi,26px)] shadow-card"
      >
        @if (denied()) {
          <h1
            #title
            tabindex="-1"
            class="m-0 font-heading text-[clamp(30px,5.25cqi,61px)] leading-[1.02] font-bold tracking-[-0.055em] text-balance outline-none"
          >
            {{ t('photoDrop.denied.title') }}
          </h1>
          <p class="m-0 text-sm text-muted-foreground">
            {{ t('photoDrop.denied.text') }}
          </p>
        } @else {
          <p #title tabindex="-1" role="alert" class="m-0 text-sm outline-none">
            {{ t('photoDrop.denied.loadError') }}
          </p>
          <button
            z-button
            type="button"
            class="min-h-11"
            (click)="retry.emit()"
          >
            {{ t('photoDrop.denied.retry') }}
          </button>
        }
      </section>
    </ng-container>
  `,
  host: { class: '@container flex flex-col gap-6' },
})
export class EventLoadError {
  readonly error = input<unknown>(null);
  readonly listQuery = input<Params | null>(null);
  readonly retry = output();

  protected readonly base = APP_PATHS.photoDrop;
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  constructor() {
    afterNextRender(() => this.title()?.nativeElement.focus());
  }

  protected denied(): boolean {
    return isAccessDenied(this.error());
  }
}
