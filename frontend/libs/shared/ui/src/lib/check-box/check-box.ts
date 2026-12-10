import {
  booleanAttribute,
  Component,
  effect,
  input,
  model,
  viewChild,
} from '@angular/core';
import { ZardCheckboxComponent } from '@zard/components/checkbox';

/**
 * zard/ui checkbox driven by a value instead of a form: `[(checked)]` (or
 * `[checked]` with `(checkedChange)`). For checkboxes that are not form fields (row
 * selection, a toggle stored in a signal). The label is the content; with
 * `labelHidden` it is only read by screen readers.
 */
@Component({
  selector: 'app-check-box',
  imports: [ZardCheckboxComponent],
  template: `
    <z-checkbox
      #box
      [zDisabled]="disabled()"
      (checkChange)="checked.set($event)"
    >
      <span [class.sr-only]="labelHidden()"><ng-content /></span>
    </z-checkbox>
  `,
  host: { class: 'inline-flex' },
})
export class CheckBox {
  readonly checked = model<boolean>(false);
  readonly disabled = input<boolean>(false);
  readonly labelHidden = input(false, { transform: booleanAttribute });

  private readonly box = viewChild.required<ZardCheckboxComponent>('box');

  constructor() {
    effect(() => this.box().writeValue(this.checked()));
  }
}
