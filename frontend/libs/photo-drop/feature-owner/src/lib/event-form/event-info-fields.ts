import {
  Component,
  computed,
  effect,
  inject,
  input,
  model,
  signal,
} from '@angular/core';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import { PHOTO_DROP_LIMITS } from '@fr-tech/photo-drop/data-access';
import { PreferencesStore } from '@fr-tech/shared/state';
import { DateTimeField } from '@fr-tech/shared/ui/date-time';
import { fieldErrorKey } from '@fr-tech/shared/util-i18n';
import { ZardInputComponent } from '@zard/components/input';
import { ZardTextareaComponent } from '@zard/components/textarea';

import { isPhotoDropKey, type PhotoDropKey } from '../photo-drop-keys';
import { FIELD_LABEL, HINT } from '../shared/styles';
import type { EventFormModel } from './event-form-model';

const COVER_TYPES = ['image/jpeg', 'image/png'];

/** Step 1 of the wizard (`EventCreate`): name, date, signature, greeting, cover. */
@Component({
  selector: 'app-event-info-fields',
  imports: [
    DateTimeField,
    FormField,
    TranslocoDirective,
    ZardInputComponent,
    ZardTextareaComponent,
  ],
  templateUrl: './event-info-fields.html',
  host: { class: 'flex flex-col gap-5' },
})
export class EventInfoFields {
  readonly form = input.required<FieldTree<EventFormModel>>();
  /** New cover file (null = none chosen). */
  readonly cover = model<File | null>(null);
  /** The event already has a cover (edit): shown until replaced or removed. */
  readonly existingCover = input<string | null>(null);
  readonly removeExisting = model(false);
  /** Text why the cover cannot be changed now (closed or lost drive); removing still works. */
  readonly coverLocked = input<string | null>(null);

  protected readonly limits = PHOTO_DROP_LIMITS;
  protected readonly locale = inject(PreferencesStore).language;
  protected readonly label = FIELD_LABEL;
  protected readonly hint = HINT;
  protected readonly coverError = signal(false);
  protected readonly preview = signal<string | null>(null);
  protected readonly shown = computed(
    () =>
      this.preview() ?? (this.removeExisting() ? null : this.existingCover()),
  );

  constructor() {
    effect((onCleanup) => {
      const file = this.cover();
      if (!file) {
        this.preview.set(null);
        return;
      }
      const url = URL.createObjectURL(file);
      this.preview.set(url);
      onCleanup(() => URL.revokeObjectURL(url));
    });
  }

  protected error(
    name: 'name' | 'organizerLabel' | 'greeting',
  ): PhotoDropKey | null {
    return fieldErrorKey(
      this.form()[name](),
      isPhotoDropKey,
      'photoDrop.wizard.event.required',
    );
  }

  protected pick(event: Event): void {
    const target = event.target;
    if (!(target instanceof HTMLInputElement)) return;
    const file = target.files?.[0] ?? null;
    target.value = '';
    if (!file) return;
    const ok =
      COVER_TYPES.includes(file.type) &&
      file.size <= PHOTO_DROP_LIMITS.coverBytes;
    this.coverError.set(!ok);
    if (ok) this.cover.set(file);
  }

  protected readonly changed = computed(
    () => this.cover() !== null || this.removeExisting(),
  );

  protected undo(): void {
    this.cover.set(null);
    this.removeExisting.set(false);
    this.coverError.set(false);
  }

  protected clear(): void {
    this.cover.set(null);
    this.removeExisting.set(true);
  }
}
