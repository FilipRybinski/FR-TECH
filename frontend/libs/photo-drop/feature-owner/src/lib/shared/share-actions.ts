import { DOCUMENT, inject, Service } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { qrPngDataUrl, qrSvgFile } from '@fr-tech/photo-drop/ui';
import { SnackbarStore } from '@fr-tech/shared/state';

import { qrFileName } from './format';

/** Copy, download and share of a guest link (§ 3.3, § 7 "Udostępnianie"). */
@Service()
export class ShareActions {
  private readonly document = inject(DOCUMENT);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);

  async copy(url: string): Promise<boolean> {
    try {
      await navigator.clipboard.writeText(url);
    } catch {
      return false;
    }
    this.snackbar.success(
      this.transloco.translate('photoDrop.share.copiedToast'),
      this.transloco.translate('photoDrop.share.copiedText'),
    );
    return true;
  }

  async downloadPng(url: string, name: string): Promise<void> {
    this.save(await qrPngDataUrl(url), qrFileName(name, 'png'));
  }

  downloadSvg(url: string, name: string): void {
    const blob = new Blob([qrSvgFile(url)], { type: 'image/svg+xml' });
    const href = URL.createObjectURL(blob);
    this.save(href, qrFileName(name, 'svg'));
    setTimeout(() => URL.revokeObjectURL(href), 1000);
  }

  /** Web Share API where available, otherwise "Kopiuj link". */
  async share(url: string, name: string): Promise<void> {
    const data = {
      title: name,
      text: this.transloco.translate('photoDrop.share.shareText', { name }),
      url,
    };
    if (typeof navigator.share === 'function') {
      try {
        await navigator.share(data);
        return;
      } catch (error) {
        if (error instanceof DOMException && error.name === 'AbortError')
          return;
      }
    }
    await this.copy(url);
  }

  private save(href: string, fileName: string): void {
    const link = this.document.createElement('a');
    link.href = href;
    link.download = fileName;
    link.rel = 'noopener';
    link.click();
  }
}
