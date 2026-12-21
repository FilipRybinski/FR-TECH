import { startOfToday } from 'date-fns';
import { SkeletonPage } from '@fr-tech/shared/ui';
import { EventLoadError } from '../shared/event-load-error';
import { PhotoDropBack } from '../shared/photo-drop-back';
import {
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  eventQueryOptions,
  PhotoDropApi,
  photoDropKeys,
} from '@fr-tech/photo-drop/data-access';
import { PreferencesStore, SnackbarStore } from '@fr-tech/shared/state';
import { DateTimeField } from '@fr-tech/shared/ui/date-time';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { CloudStep } from '../cloud-step/cloud-step';
import type { PhotoDropKey } from '../photo-drop-keys';
import { errorKey } from '../shared/errors';
import { fromLocalInput, toLocalInput } from '../shared/format';
import { CARD, FIELD_LABEL, HINT } from '../shared/styles';
import type { TestResultDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

/**
 * /app/photo-drop/:eventId/connect (`EventDetail` "Połącz ponownie / zmień
 * chmurę", "Otwórz ponownie"): wizard step 2 for an existing event, then
 * `reopen` (closed) or `PUT …/storage` (active).
 */
@Component({
  selector: 'app-photo-drop-connect',
  imports: [
    EventLoadError,
    SkeletonPage,
    PhotoDropBack,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    CloudStep,
    DateTimeField,
  ],
  templateUrl: './connect-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class ConnectPage {
  private readonly api = inject(PhotoDropApi);
  private readonly router = inject(Router);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);
  protected readonly locale = inject(PreferencesStore).language;
  /** Days before today cannot be picked as the closing date. */
  protected readonly today = startOfToday();

  readonly eventId = input.required<string>();
  readonly pendingConnectionId = input<string | undefined>(undefined);
  readonly error = input<string | undefined>(undefined);

  protected readonly event = injectQuery(() =>
    eventQueryOptions(this.api, this.eventId()),
  );
  protected readonly pendingId = linkedSignal<string | null>(
    () => this.pendingConnectionId() ?? null,
  );
  protected readonly tested = signal<TestResultDto | null>(null);
  protected readonly closesAt = linkedSignal(() => {
    const at = this.event.data()?.closesAt ?? null;
    return at && new Date(at).getTime() > Date.now() ? toLocalInput(at) : '';
  });
  protected readonly saving = signal(false);
  protected readonly submitError = signal<PhotoDropKey | null>(null);

  protected readonly card = CARD;
  protected readonly label = FIELD_LABEL;
  protected readonly hint = HINT;
  protected readonly listPath = APP_PATHS.photoDrop;
  protected readonly reopening = computed(
    () => this.event.data()?.status === 'closed',
  );
  protected readonly returnTo = computed(
    () => `${APP_PATHS.photoDrop}/${this.eventId()}/connect`,
  );
  protected readonly canSave = computed(
    () => this.pendingId() !== null && this.tested()?.ok === true,
  );

  protected async save(): Promise<void> {
    const pendingId = this.pendingId();
    if (!pendingId || !this.canSave()) return;
    this.saving.set(true);
    this.submitError.set(null);
    try {
      const id = this.eventId();
      const updated = this.reopening()
        ? await this.api.reopen(id, pendingId, fromLocalInput(this.closesAt()))
        : await this.api.replaceStorage(id, pendingId);
      this.queryClient.setQueryData(photoDropKeys.event(id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.snackbar.success(
        this.transloco.translate(
          this.reopening()
            ? 'photoDrop.detail.reopenedToast'
            : 'photoDrop.detail.storageToast',
        ),
      );
      await this.router.navigate([this.listPath, id]);
    } catch (error) {
      this.submitError.set(errorKey(error));
    } finally {
      this.saving.set(false);
    }
  }

  protected async cancel(): Promise<void> {
    const id = this.pendingId();
    if (id) await this.api.cancelConnection(id).catch(() => undefined);
    await this.router.navigate([this.listPath, this.eventId()]);
  }
}
