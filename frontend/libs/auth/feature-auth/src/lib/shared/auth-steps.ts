import { Component, computed, input } from '@angular/core';

/**
 * "Krok 1 z 2" of the mockup (`.step`): one bar per step (24 × 6 px, the done and current ones in the brand color) and the
 * label. The label comes translated from the parent, so the component has no text of its own.
 */
@Component({
  selector: 'app-auth-steps',
  template: `
    <span class="flex gap-1" aria-hidden="true">
      @for (bar of bars(); track $index) {
        <span
          class="h-1.5 w-6 rounded-full"
          [class]="bar ? 'bg-primary' : 'bg-border'"
        ></span>
      }
    </span>
    <span class="text-[0.8125rem] font-semibold text-brand">{{ label() }}</span>
  `,
  host: { class: 'flex items-center gap-2.5' },
})
export class AuthSteps {
  readonly current = input.required<number>();
  readonly total = input.required<number>();
  readonly label = input.required<string>();

  protected readonly bars = computed<boolean[]>(() =>
    Array.from({ length: this.total() }, (_, index) => index < this.current()),
  );
}
