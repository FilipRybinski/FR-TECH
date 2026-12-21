import { ZardButtonComponent } from '@zard/components/button';
import { Component, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';

/** Bar of the selection mode: count, clear, select visible, folder, delete and the sharing note. */
@Component({
  selector: 'app-selection-bar',
  imports: [ZardButtonComponent, TranslocoDirective],
  host: { class: 'flex flex-col gap-3' },
  template: `
    <ng-container *transloco="let t">
      <div
        role="toolbar"
        class="flex flex-wrap items-center gap-2 rounded-[14px] border border-border bg-card p-3 shadow-card"
        [attr.aria-label]="t('photoDrop.gallery.selection.barLabel')"
      >
        <strong class="me-auto text-sm" aria-live="polite">{{
          t('photoDrop.gallery.selection.count', { count: count() })
        }}</strong>
        <button
          z-button
          zType="ghost"
          type="button"
          class="min-h-11"
          (click)="cleared.emit()"
        >
          {{ t('photoDrop.gallery.selection.clear') }}
        </button>
        <button
          z-button
          zType="outline"
          type="button"
          class="min-h-11"
          (click)="visibleSelected.emit()"
        >
          {{ t('photoDrop.gallery.selection.visible') }}
        </button>
        @if (folderUrl(); as url) {
          <a
            z-button
            zType="outline"
            class="min-h-11"
            target="_blank"
            rel="noopener"
            [href]="url"
            [attr.aria-label]="t('photoDrop.gallery.openFolder')"
            >{{ t('photoDrop.gallery.selection.folder') }}</a
          >
        }
        <button
          z-button
          zType="destructive"
          type="button"
          class="min-h-11 text-red-800 dark:text-red-300"
          [zDisabled]="count() === 0"
          (click)="removed.emit()"
        >
          {{ t('photoDrop.gallery.selection.delete') }}
        </button>
      </div>
      <details
        class="rounded-[14px] border border-border bg-card px-4 py-2 text-sm shadow-card"
      >
        <summary class="min-h-11 cursor-pointer py-2.5 font-medium">
          {{ t('photoDrop.gallery.share.title') }}
        </summary>
        <p class="m-0 pb-2 text-muted-foreground">
          {{ t('photoDrop.gallery.share.text') }}
        </p>
        <button
          z-button
          zType="outline"
          type="button"
          class="mb-2 min-h-11"
          [zDisabled]="true"
        >
          {{ t('photoDrop.gallery.share.selected') }}
        </button>
      </details>
    </ng-container>
  `,
})
export class SelectionBar {
  readonly count = input.required<number>();
  /** Valid cloud folder URL or `null` (then no Folder button). */
  readonly folderUrl = input<string | null>(null);
  readonly cleared = output();
  readonly visibleSelected = output();
  readonly removed = output();
}
