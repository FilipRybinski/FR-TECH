import { Component, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCircleAlert,
  lucideCircleCheck,
  lucideClock,
  lucideInfo,
  lucideTriangleAlert,
} from '@ng-icons/lucide';

export type AuthAlertTone = 'err' | 'warn' | 'ok' | 'info';

const TONE_CLASS: Record<AuthAlertTone, string> = {
  err: 'border-destructive/40 bg-destructive/10',
  warn: 'border-warning/40 bg-warning/10',
  ok: 'border-success/40 bg-success/10',
  info: 'border-primary/30 bg-accent',
};
const ICON_CLASS: Record<AuthAlertTone, string> = {
  err: 'text-destructive',
  warn: 'text-warning',
  ok: 'text-success',
  info: 'text-brand',
};
const ICON: Record<AuthAlertTone, string> = {
  err: 'lucideCircleAlert',
  warn: 'lucideTriangleAlert',
  ok: 'lucideCircleCheck',
  info: 'lucideInfo',
};

/**
 * Message box of the auth screens (mockup `.alert`: 12 px padding and radius, 20 px icon, bold title, text below).
 * Errors and warnings are announced (`role="alert"`), the rest is a status.
 */
@Component({
  selector: 'app-auth-alert',
  imports: [NgIcon],
  viewProviders: [
    provideIcons({
      lucideCircleAlert,
      lucideCircleCheck,
      lucideClock,
      lucideInfo,
      lucideTriangleAlert,
    }),
  ],
  template: `
    <ng-icon
      [name]="icon() ?? iconName()"
      size="20"
      class="mt-px flex-none"
      [class]="iconClass()"
      aria-hidden="true"
    />
    <div class="flex min-w-0 flex-col gap-0.5 text-sm leading-snug">
      @if (title(); as heading) {
        <strong class="font-semibold">{{ heading }}</strong>
      }
      <span class="text-muted-foreground"><ng-content /></span>
    </div>
  `,
  host: {
    class: 'flex items-start gap-2.5 rounded-xl border p-3',
    '[class]': 'toneClass()',
    '[attr.role]': "tone() === 'err' || tone() === 'warn' ? 'alert' : 'status'",
  },
})
export class AuthAlert {
  readonly tone = input<AuthAlertTone>('info');
  readonly title = input<string>('');
  /** Replaces the icon of the tone (e.g. `lucideClock`, must be provided by this component). */
  readonly icon = input<string | undefined>(undefined);

  protected toneClass(): string {
    return TONE_CLASS[this.tone()];
  }
  protected iconClass(): string {
    return ICON_CLASS[this.tone()];
  }
  protected iconName(): string {
    return ICON[this.tone()];
  }
}
