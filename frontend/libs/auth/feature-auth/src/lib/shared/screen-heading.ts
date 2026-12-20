import { Component, input } from '@angular/core';
import { NgIcon } from '@ng-icons/core';

import { HEADING_CLASS } from '../field-classes';

/**
 * Icon tile + title + lead at the top of the e-mail link screens (title as on the login, design V3).
 * The icon must be provided by the parent (provideIcons).
 */
@Component({
  selector: 'app-screen-heading',
  imports: [NgIcon],
  template: `
    @if (icon()) {
      <span
        class="flex size-12 items-center justify-center rounded-[14px]"
        [class]="
          tone() === 'success'
            ? 'bg-success text-white'
            : tone() === 'primary'
              ? 'bg-primary text-primary-foreground'
              : 'bg-accent text-brand'
        "
      >
        <ng-icon [name]="icon()" size="24" aria-hidden="true" />
      </span>
    }
    <h1 [class]="headingClass">
      {{ title() }}
    </h1>
    @if (lead(); as text) {
      <p class="m-0 text-[0.9375rem] leading-relaxed text-muted-foreground">
        {{ text }}
      </p>
    }
  `,
  host: { class: 'flex flex-col items-start gap-3' },
})
export class ScreenHeading {
  protected readonly headingClass = HEADING_CLASS;
  readonly icon = input<string>('');
  readonly title = input.required<string>();
  readonly lead = input<string>('');
  readonly tone = input<'accent' | 'primary' | 'success'>('accent');
}
