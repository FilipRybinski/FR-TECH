import { SkeletonPage } from '@fr-tech/shared/ui';
import { EventLoadError } from '../shared/event-load-error';
import { PhotoDropBack } from '../shared/photo-drop-back';
import {
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { form, validateStandardSchema } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  eventQueryOptions,
  PhotoDropApi,
  photoDropKeys,
} from '@fr-tech/photo-drop/data-access';
import { SnackbarStore } from '@fr-tech/shared/state';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import {
  closesAtInPast,
  emptyEventForm,
  eventFormFrom,
  eventFormSchema,
  pinMissing,
  toRequest,
} from '../event-form/event-form-model';
import { EventInfoFields } from '../event-form/event-info-fields';
import { EventRulesFields } from '../event-form/event-rules-fields';
import type { PhotoDropKey } from '../photo-drop-keys';
import { errorKey } from '../shared/errors';
import { CARD } from '../shared/styles';

/** /app/photo-drop/:eventId/edit ("Edytuj", "Edytuj zasady"): steps 1 and 3 of the wizard. */
@Component({
  selector: 'app-photo-drop-edit',
  imports: [
    EventLoadError,
    SkeletonPage,
    PhotoDropBack,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    EventInfoFields,
    EventRulesFields,
  ],
  templateUrl: './event-edit-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class EventEditPage {
  private readonly api = inject(PhotoDropApi);
  private readonly router = inject(Router);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);

  readonly eventId = input.required<string>();

  protected readonly event = injectQuery(() =>
    eventQueryOptions(this.api, this.eventId()),
  );
  protected readonly model = signal(emptyEventForm());
  protected readonly form = form(this.model, (path) =>
    validateStandardSchema(path, eventFormSchema),
  );
  protected readonly cover = signal<File | null>(null);
  protected readonly removeCover = signal(false);
  protected readonly saving = signal(false);
  protected readonly tried = signal(false);
  protected readonly submitError = signal<PhotoDropKey | null>(null);
  private loaded = false;

  protected readonly card = CARD;
  protected readonly base = APP_PATHS.photoDrop;
  protected readonly hasPin = computed(
    () => this.event.data()?.rules.requiresPin ?? false,
  );
  protected readonly existingCover = computed(() => {
    const e = this.event.data();
    return e?.hasCover && e.status === 'active'
      ? this.api.coverUrl(e.code)
      : null;
  });
  protected readonly pastClose = computed(
    () => this.tried() && closesAtInPast(this.model()),
  );
  protected readonly noPin = computed(
    () => this.tried() && pinMissing(this.model(), this.hasPin()),
  );

  constructor() {
    effect(() => {
      const e = this.event.data();
      if (e && !this.loaded) {
        this.loaded = true;
        untracked(() => this.model.set(eventFormFrom(e)));
      }
    });
  }

  protected async save(): Promise<void> {
    this.tried.set(true);
    this.form.name().markAsTouched();
    const model = this.model();
    if (
      this.form().invalid() ||
      closesAtInPast(model) ||
      pinMissing(model, this.hasPin())
    )
      return;
    this.saving.set(true);
    this.submitError.set(null);
    try {
      const id = this.eventId();
      let updated = await this.api.updateEvent(
        id,
        toRequest(model, this.hasPin()),
      );
      const cover = this.cover();
      if (cover) updated = await this.api.setCover(id, cover);
      else if (this.removeCover() && updated.hasCover)
        updated = await this.api.removeCover(id);
      this.queryClient.setQueryData(photoDropKeys.event(id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.snackbar.success(
        this.transloco.translate('photoDrop.detail.savedToast'),
      );
      await this.router.navigate([this.base, id]);
    } catch (error) {
      this.submitError.set(errorKey(error));
    } finally {
      this.saving.set(false);
    }
  }
}
