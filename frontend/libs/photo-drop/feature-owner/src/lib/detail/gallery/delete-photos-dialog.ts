import { ZardButtonComponent } from '@zard/components/button';
import {
  Component,
  effect,
  type ElementRef,
  input,
  output,
  viewChild,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';

/** Confirmation of the bulk delete. Rendered only while open (`@if`), shown modally. */
@Component({
  selector: 'app-delete-photos-dialog',
  imports: [ZardButtonComponent, TranslocoDirective],
  template: `
    <ng-container *transloco="let t">
      <dialog
        #dialog
        class="m-auto w-[min(92vw,28rem)] rounded-[14px] border border-border bg-card p-5 text-card-foreground shadow-card backdrop:bg-foreground/40"
        aria-labelledby="delete-photos-title"
        (cancel)="$event.preventDefault(); cancelled.emit()"
      >
        <h2 id="delete-photos-title" class="m-0 text-lg font-semibold">
          {{ t('photoDrop.gallery.deleteDialog.title') }}
        </h2>
        <p class="mt-2 mb-0 text-sm text-muted-foreground">
          {{ t('photoDrop.gallery.deleteDialog.text') }}
        </p>
        <p class="mt-3 mb-0 text-sm font-semibold">
          {{ t('photoDrop.gallery.deleteDialog.count', { count: count() }) }}
        </p>
        <div class="mt-5 flex flex-wrap justify-end gap-2">
          <button
            z-button
            zType="outline"
            type="button"
            class="min-h-11"
            [zDisabled]="busy()"
            (click)="cancelled.emit()"
          >
            {{ t('photoDrop.gallery.deleteDialog.cancel') }}
          </button>
          <button
            z-button
            zType="destructive"
            type="button"
            class="min-h-11 text-red-800 dark:text-red-300"
            [zDisabled]="busy()"
            [attr.aria-busy]="busy()"
            (click)="confirmed.emit()"
          >
            {{
              busy()
                ? t('photoDrop.gallery.deleteDialog.busy')
                : t('photoDrop.gallery.deleteDialog.confirm')
            }}
          </button>
        </div>
      </dialog>
    </ng-container>
  `,
})
export class DeletePhotosDialog {
  readonly count = input.required<number>();
  readonly busy = input(false);
  readonly confirmed = output();
  readonly cancelled = output();

  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('dialog');

  constructor() {
    effect(() => {
      const el = this.dialog()?.nativeElement;
      if (el && !el.open) el.showModal();
    });
  }
}
