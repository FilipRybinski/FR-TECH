import { Component, computed, input } from '@angular/core';

export type PillTone = 'success' | 'muted' | 'warning' | 'destructive' | 'info';

const TONES: Record<PillTone, string> = {
  success: 'text-success',
  muted: 'text-muted-foreground',
  warning: 'text-warning',
  destructive: 'text-destructive',
  info: 'text-info',
};

/** Status of an event or connection: a dot and a short label (design `.pill`). */
@Component({
  selector: 'app-status-pill',
  template: `<span
      aria-hidden="true"
      class="size-2 rounded-full bg-current"
    ></span
    ><span class="text-foreground">{{ label() }}</span>`,
  host: {
    '[class]': 'classes()',
  },
})
export class StatusPill {
  readonly label = input.required<string>();
  readonly tone = input<PillTone>('muted');

  protected readonly classes = computed(
    () =>
      `inline-flex items-center gap-1.5 rounded-full border border-border bg-card px-2.5 py-0.5 text-xs font-semibold ${TONES[this.tone()]}`,
  );
}
