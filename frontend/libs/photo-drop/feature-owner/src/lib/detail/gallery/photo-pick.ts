import { checkboxVariants } from '@zard/components/checkbox';
import { Component, input, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCheck } from '@ng-icons/lucide';

/**
 * Checkbox of one photo (tile, table row or compact row). The whole label is a
 * 44 px touch target; the position is set by the host class of the parent.
 */
@Component({
  selector: 'app-photo-pick',
  imports: [NgIcon],
  viewProviders: [provideIcons({ lucideCheck })],
  host: { class: 'inline-flex' },
  template: `
    <label
      class="relative flex size-11 cursor-pointer items-center justify-center"
    >
      <input
        type="checkbox"
        [class]="box"
        [checked]="checked()"
        [attr.aria-label]="label()"
        (change)="toggled.emit()"
      />
      @if (checked()) {
        <ng-icon
          name="lucideCheck"
          class="pointer-events-none absolute text-primary-foreground"
          size="12"
          aria-hidden="true"
        />
      }
    </label>
  `,
})
export class PhotoPick {
  readonly checked = input.required<boolean>();
  /** Already translated: "Zaznacz zdjęcie: {nazwa}". */
  readonly label = input.required<string>();
  readonly toggled = output();

  protected readonly box = checkboxVariants();
}
