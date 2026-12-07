import { Component, inject, input } from '@angular/core';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import type { GuestNameMode } from '@myapp/photo-drop/data-access';
import { PreferencesStore } from '@myapp/shared/state';
import { DateTimeField } from '@myapp/shared/ui/date-time';
import { ZardSwitchComponent } from '@zard/components/switch';

import {
  CHOICE,
  CHOICE_OFF,
  CHOICE_ON,
  FIELD_LABEL,
  HINT,
} from '../shared/styles';
import {
  type EventFormModel,
  LIMIT_CHOICES,
  NAME_MODES,
} from './event-form-model';

const NAME_KEYS: Record<
  GuestNameMode,
  'nameOptional' | 'nameRequired' | 'nameNone'
> = {
  optional: 'nameOptional',
  required: 'nameRequired',
  none: 'nameNone',
};

/** Step 3 of the wizard (`EventCreate` "Zasady zbiórki"), also the edit page. */
@Component({
  selector: 'app-event-rules-fields',
  imports: [DateTimeField, FormField, TranslocoDirective, ZardSwitchComponent],
  templateUrl: './event-rules-fields.html',
  host: { class: 'flex flex-col gap-6' },
})
export class EventRulesFields {
  readonly form = input.required<FieldTree<EventFormModel>>();
  /** The event already has a PIN (edit): an empty field keeps it. */
  readonly hasPin = input(false);
  readonly closesAtPast = input(false);
  readonly pinMissing = input(false);

  protected readonly limits = LIMIT_CHOICES;
  protected readonly locale = inject(PreferencesStore).language;
  /** Days before today cannot be picked as the closing date. */
  protected readonly today = new Date(new Date().setHours(0, 0, 0, 0));
  protected readonly modes = NAME_MODES;
  protected readonly label = FIELD_LABEL;
  protected readonly hint = HINT;

  protected choice(on: boolean): string {
    return `${CHOICE} ${on ? CHOICE_ON : CHOICE_OFF}`;
  }

  protected nameKey(mode: GuestNameMode): string {
    return `photoDrop.wizard.rules.${NAME_KEYS[mode]}`;
  }
}
