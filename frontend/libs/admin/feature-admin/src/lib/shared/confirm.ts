import { inject, Service } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { ZardAlertDialogService } from '@zard/components/alert-dialog';

export interface ConfirmOptions {
  title: string;
  text: string;
  ok: string;
  destructive?: boolean;
}

/**
 * The dialog renders its description with `[innerHTML]`; the text carries names typed by users, so it goes in as
 * plain text (Angular's sanitizer would still let `<img src>` or links through).
 */
function escapeHtml(text: string): string {
  return text
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

/** "Are you sure?" before an action that changes someone's access. */
@Service()
export class AdminConfirm {
  private readonly dialog = inject(ZardAlertDialogService);
  private readonly transloco = inject(TranslocoService);

  /** True when the administrator confirmed; false on cancel. */
  ask(options: ConfirmOptions): Promise<boolean> {
    return new Promise<boolean>((resolve) => {
      this.dialog.confirm({
        zTitle: options.title,
        zDescription: escapeHtml(options.text),
        zOkText: options.ok,
        zCancelText: this.transloco.translate('admin.common.cancel'),
        zOkDestructive: options.destructive ?? false,
        zOnOk: () => resolve(true),
        zOnCancel: () => resolve(false),
      });
    });
  }
}
