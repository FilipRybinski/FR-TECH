import { ZardButtonComponent } from '@zard/components/button';
import {
  Component,
  DestroyRef,
  effect,
  inject,
  type ElementRef,
  input,
  output,
  viewChild,
} from '@angular/core';

let nextId = 0;

/**
 * A modal question with two buttons and free content (rotate link, unsaved changes,
 * review of changes). Rendered only while open (`@if`); Esc and "back" button send `cancelled`.
 */
@Component({
  selector: 'app-confirm-dialog',
  imports: [ZardButtonComponent],
  template: `
    <dialog
      #dialog
      class="m-auto max-h-[90dvh] w-[min(92vw,34rem)] overflow-y-auto rounded-[14px] border border-border bg-card p-5 text-card-foreground shadow-card backdrop:bg-foreground/40"
      [attr.aria-labelledby]="titleId"
      (cancel)="$event.preventDefault(); cancelled.emit()"
    >
      <h2 [id]="titleId" class="m-0 text-lg font-semibold">{{ heading() }}</h2>
      <div class="mt-2 text-sm text-muted-foreground">
        <ng-content />
      </div>
      <div class="mt-5 flex flex-wrap justify-end gap-2">
        <button
          z-button
          zType="outline"
          type="button"
          class="min-h-11"
          [zDisabled]="busy()"
          (click)="cancelled.emit()"
        >
          {{ cancelLabel() }}
        </button>
        <button
          z-button
          type="button"
          class="min-h-11"
          [zType]="danger() ? 'destructive' : 'default'"
          [class.text-red-800]="danger()"
          [class.dark:text-red-300]="danger()"
          [zDisabled]="busy()"
          [attr.aria-busy]="busy()"
          (click)="confirmed.emit()"
        >
          {{ confirmLabel() }}
        </button>
      </div>
    </dialog>
  `,
})
export class ConfirmDialog {
  readonly heading = input.required<string>();
  readonly confirmLabel = input.required<string>();
  readonly cancelLabel = input.required<string>();
  readonly danger = input(false);
  readonly busy = input(false);
  readonly confirmed = output();
  readonly cancelled = output();

  protected readonly titleId = `pd-dialog-${nextId++}`;
  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('dialog');

  constructor() {
    // The dialog is removed from the DOM when closed, so the browser cannot return focus by itself:
    // give it back to the element that opened the dialog (Esc, "back" and the confirmed action alike).
    const opener = document.activeElement;
    inject(DestroyRef).onDestroy(() => {
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus();
    });
    effect(() => {
      const el = this.dialog()?.nativeElement;
      if (el && !el.open) el.showModal();
    });
  }
}
