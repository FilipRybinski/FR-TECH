import { Component, input } from '@angular/core';
import { RouterLink, type Params } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideArrowLeft } from '@ng-icons/lucide';

@Component({
  selector: 'app-photo-drop-back',
  imports: [RouterLink, NgIcon],
  viewProviders: [provideIcons({ lucideArrowLeft })],
  template: `
    <a
      class="inline-flex min-h-11 items-center gap-2 rounded-lg px-2.5 text-sm font-medium hover:bg-accent hover:text-accent-foreground focus-visible:outline-2 focus-visible:outline-ring"
      [routerLink]="destination()"
      [queryParams]="query()"
    >
      <ng-icon name="lucideArrowLeft" size="16" aria-hidden="true" />
      {{ label() }}
    </a>
  `,
  host: { class: 'self-start print:hidden' },
})
export class PhotoDropBack {
  readonly destination = input.required<string | readonly string[]>();
  readonly label = input.required<string>();
  readonly query = input<Params | null>(null);
}
