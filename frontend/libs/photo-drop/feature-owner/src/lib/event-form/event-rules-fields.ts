import { startOfToday } from 'date-fns';
import { Component, inject, input } from '@angular/core';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import { PinCells } from '@fr-tech/photo-drop/ui';
import { PreferencesStore } from '@fr-tech/shared/state';
import { DateTimeField } from '@fr-tech/shared/ui/date-time';
import { ZardNativeSelectDirective } from '@zard/components/native-select';
import { ZardSwitchComponent } from '@zard/components/switch';

import { FIELD_LABEL, HINT } from '../shared/styles';
import {
  type EventFormModel,
  LIMIT_CHOICES,
  NAME_MODES,
} from './event-form-model';
import type { EventRulesDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

const NAME_KEYS: Record<
  EventRulesDto['guestNameMode'],
  'nameOptional' | 'nameRequired' | 'nameNone'
> = {
  optional: 'nameOptional',
  required: 'nameRequired',
  none: 'nameNone',
};

/** Step 3 of the wizard (`EventCreate` "Zasady zbiórki"), also the edit page. */
@Component({
  selector: 'app-event-rules-fields',
  imports: [
    DateTimeField,
    FormField,
    PinCells,
    ZardNativeSelectDirective,
    TranslocoDirective,
    ZardSwitchComponent,
  ],
  templateUrl: './event-rules-fields.html',
  host: { class: 'flex flex-col gap-6' },
})
export class EventRulesFields {
  readonly form = input.required<FieldTree<EventFormModel>>();
  /** The event already has a PIN (edit): an empty field keeps it. */
  readonly hasPin = input(false);
  readonly closesAtPast = input(false);
  readonly pinMissing = input(false);
  /** The edit page shows the PIN in its own "Dostęp" section. */
  readonly showPin = input(true);

  protected readonly limits = LIMIT_CHOICES;
  protected readonly locale = inject(PreferencesStore).language;
  /** Days before today cannot be picked as the closing date. */
  protected readonly today = startOfToday();
  protected readonly modes = NAME_MODES;
  protected readonly label = FIELD_LABEL;
  protected readonly hint = HINT;

  protected setName(event: Event): void {
    if (!(event.target instanceof HTMLSelectElement)) return;
    const value = event.target.value;
    const mode = NAME_MODES.find((m) => m === value);
    if (mode) this.form().guestNameMode().value.set(mode);
  }

  protected setLimit(event: Event): void {
    if (!(event.target instanceof HTMLSelectElement)) return;
    const limit = Number(event.target.value);
    if (LIMIT_CHOICES.includes(limit)) this.form().limit().value.set(limit);
  }

  protected nameKey(mode: EventRulesDto['guestNameMode']): string {
    return `photoDrop.wizard.rules.${NAME_KEYS[mode]}`;
  }
}
