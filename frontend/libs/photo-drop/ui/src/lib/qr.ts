import { Component, computed, input } from '@angular/core';
import QRCode from 'qrcode';

/** Dark modules of a QR code as one SVG path (1 unit = 1 module, quiet zone 2). */
export interface QrMatrix {
  size: number;
  path: string;
}

const QUIET = 2;

export function qrMatrix(text: string): QrMatrix {
  const code = QRCode.create(text, { errorCorrectionLevel: 'M' });
  const n = code.modules.size;
  let path = '';
  for (let y = 0; y < n; y++) {
    for (let x = 0; x < n; x++) {
      if (code.modules.get(y, x)) path += `M${x + QUIET} ${y + QUIET}h1v1h-1z`;
    }
  }
  return { size: n + QUIET * 2, path };
}

/** Standalone SVG file (download, poster): fixed light colors, sharp in print. */
export function qrSvgFile(text: string): string {
  const { size, path } = qrMatrix(text);
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${size} ${size}" shape-rendering="crispEdges"><rect width="${size}" height="${size}" fill="white"/><path d="${path}" fill="black"/></svg>`;
}

/** PNG data URL, 1024 px (download "Pobierz QR (PNG)"). */
export async function qrPngDataUrl(text: string): Promise<string> {
  return QRCode.toDataURL(text, {
    errorCorrectionLevel: 'M',
    width: 1024,
    margin: QUIET,
  });
}

/**
 * QR code of a guest link (DASHBOARD-AND-PHOTO-DROP § 3.3): generated in the
 * browser, drawn with theme tokens; `inactive` greys it out with a label.
 */
@Component({
  selector: 'app-qr',
  template: `
    <svg
      role="img"
      class="block size-full"
      [attr.viewBox]="'0 0 ' + matrix().size + ' ' + matrix().size"
      [attr.aria-label]="label()"
      shape-rendering="crispEdges"
    >
      <rect
        [attr.width]="matrix().size"
        [attr.height]="matrix().size"
        class="fill-print"
      />
      <path [attr.d]="matrix().path" class="fill-print-foreground" />
    </svg>
    @if (inactive(); as text) {
      <span
        class="absolute inset-0 flex items-center justify-center rounded-[inherit] bg-card/80 text-sm font-semibold text-muted-foreground"
        >{{ text }}</span
      >
    }
  `,
  host: { class: 'relative block aspect-square overflow-hidden rounded-lg' },
})
export class Qr {
  readonly value = input.required<string>();
  readonly label = input.required<string>();
  /** Text over a greyed code ("Nieaktywny"); null = active. */
  readonly inactive = input<string | null>(null);

  protected readonly matrix = computed(() => qrMatrix(this.value()));
}
