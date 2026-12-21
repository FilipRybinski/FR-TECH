import { PhotoDropBack } from '../shared/photo-drop-back';
import {
  Component,
  computed,
  effect,
  inject,
  input,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { form, validateStandardSchema } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { PhotoDropApi, photoDropKeys } from '@fr-tech/photo-drop/data-access';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { CloudStep } from '../cloud-step/cloud-step';
import {
  closesAtInPast,
  emptyEventForm,
  eventFormSchema,
  pinMissing,
  toRequest,
} from '../event-form/event-form-model';
import { EventInfoFields } from '../event-form/event-info-fields';
import { EventRulesFields } from '../event-form/event-rules-fields';
import type { PhotoDropKey } from '../photo-drop-keys';
import { errorKey } from '../shared/errors';
import { formatEventDate, formatShort } from '../shared/format';
import { CARD } from '../shared/styles';
import { SharePanel } from '../share-panel/share-panel';
import {
  clearDraft,
  dataUrlToFile,
  fileToDataUrl,
  readDraft,
  writeDraft,
} from './wizard-draft';
import type {
  PhotoEventDto,
  TestResultDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

type Step = 1 | 2 | 3 | 4;

const STEPS: readonly { step: Step; label: PhotoDropKey; sub: PhotoDropKey }[] =
  [
    {
      step: 1,
      label: 'photoDrop.wizard.steps.event',
      sub: 'photoDrop.wizard.steps.eventSub',
    },
    {
      step: 2,
      label: 'photoDrop.wizard.steps.cloud',
      sub: 'photoDrop.wizard.steps.cloudSub',
    },
    {
      step: 3,
      label: 'photoDrop.wizard.steps.rules',
      sub: 'photoDrop.wizard.steps.rulesSub',
    },
    {
      step: 4,
      label: 'photoDrop.wizard.steps.share',
      sub: 'photoDrop.wizard.steps.shareSub',
    },
  ];

function toStep(value: string | undefined): Step {
  return value === '2' ? 2 : value === '3' ? 3 : 1;
}

/**
 * /app/photo-drop/new (`EventCreate*`): 4 steps, one `POST` at the end.
 * Step 2 leaves for the consent screen of the cloud and comes back with
 * `?step=2&pendingConnectionId=` (or `?error=`).
 */
@Component({
  selector: 'app-photo-drop-wizard',
  imports: [
    PhotoDropBack,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    CloudStep,
    EventInfoFields,
    EventRulesFields,
    SharePanel,
  ],
  templateUrl: './wizard-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class WizardPage {
  private readonly api = inject(PhotoDropApi);
  private readonly router = inject(Router);
  private readonly queryClient = inject(QueryClient);
  private readonly transloco = inject(TranslocoService);

  readonly step = input<string | undefined>(undefined);
  readonly pendingConnectionId = input<string | undefined>(undefined);
  readonly error = input<string | undefined>(undefined);

  private readonly draft = readDraft();
  protected readonly model = signal(this.draft?.model ?? emptyEventForm());
  protected readonly form = form(this.model, (path) =>
    validateStandardSchema(path, eventFormSchema),
  );
  protected readonly cover = signal<File | null>(null);
  protected readonly current = linkedSignal<Step>(() => {
    const step = toStep(this.step());
    return step > 1 && !untracked(this.model).name.trim() ? 1 : step;
  });
  /**
   * The connection of the wizard. Taken from `?pendingConnectionId=` by the
   * effect below (not from a linkedSignal: the template waits for the
   * translations, so nothing may read the query before it is cleaned up).
   */
  protected readonly pendingId = signal<string | null>(
    this.draft?.pendingId ?? null,
  );
  /** `?error=` of the consent screen, kept after the query is cleaned up. */
  protected readonly oauthError = signal<string | null>(null);
  protected readonly tested = signal<TestResultDto | null>(null);
  protected readonly created = signal<PhotoEventDto | null>(null);
  protected readonly saving = signal(false);
  protected readonly submitError = signal<PhotoDropKey | null>(null);
  protected readonly triedRules = signal(false);

  protected readonly steps = STEPS;
  protected readonly card = CARD;
  protected readonly listPath = APP_PATHS.photoDrop;
  protected readonly returnTo = `${APP_PATHS.photoDropNew}?step=2`;

  protected readonly canLeaveCloud = computed(
    () => this.pendingId() !== null && this.tested()?.ok === true,
  );
  protected readonly pastClose = computed(
    () => this.triedRules() && closesAtInPast(this.model()),
  );
  protected readonly noPin = computed(
    () => this.triedRules() && pinMissing(this.model(), false),
  );
  protected readonly previewDate = computed(() =>
    formatEventDate(
      this.model().eventDate || null,
      this.transloco.getActiveLang(),
    ),
  );

  constructor() {
    const cover = this.draft?.cover;
    if (cover) void dataUrlToFile(cover).then((file) => this.cover.set(file));
    // Coming back from the cloud: forget the query so a reload does not repeat it.
    effect(() => {
      const fromUrl = this.pendingConnectionId();
      const error = this.error();
      if (fromUrl || error) {
        untracked(() => {
          if (fromUrl) this.pendingId.set(fromUrl);
          if (error) this.oauthError.set(error);
          if (fromUrl)
            writeDraft({
              model: this.model(),
              pendingId: fromUrl,
              cover: this.draft?.cover ?? null,
            });
          void this.router.navigate([], {
            queryParams: { step: 2 },
            replaceUrl: true,
          });
        });
      }
    });
  }

  protected stepState(step: Step): 'done' | 'current' | 'todo' {
    const current = this.current();
    return step < current || this.created()
      ? 'done'
      : step === current
        ? 'current'
        : 'todo';
  }

  protected go(step: Step): void {
    this.current.set(step);
    void this.router.navigate([], { queryParams: { step }, replaceUrl: true });
  }

  protected toCloud(): void {
    this.form.name().markAsTouched();
    if (
      this.form.name().invalid() ||
      this.form.organizerLabel().invalid() ||
      this.form.greeting().invalid()
    )
      return;
    this.go(2);
  }

  protected toRules(): void {
    if (this.canLeaveCloud()) this.go(3);
  }

  /** Before the redirect to the consent screen. */
  protected async saveDraft(): Promise<void> {
    const file = this.cover();
    const cover = file ? await fileToDataUrl(file).catch(() => null) : null;
    writeDraft({ model: this.model(), pendingId: this.pendingId(), cover });
  }

  protected async create(): Promise<void> {
    this.triedRules.set(true);
    const pendingId = this.pendingId();
    const model = this.model();
    if (
      !pendingId ||
      closesAtInPast(model) ||
      pinMissing(model, false) ||
      this.form.pin().invalid()
    )
      return;
    this.saving.set(true);
    this.submitError.set(null);
    try {
      let event = await this.api.createEvent(
        toRequest(model, false),
        pendingId,
      );
      const cover = this.cover();
      if (cover)
        event = await this.api.setCover(event.id, cover).catch(() => event);
      clearDraft();
      this.created.set(event);
      this.current.set(4);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
    } catch (error) {
      const key = errorKey(error);
      this.submitError.set(key);
      if (
        key === 'photoDrop.errors.CONNECTION_NOT_TESTED' ||
        key === 'photoDrop.errors.CONNECTION_NOT_FOUND'
      ) {
        this.tested.set(null);
        this.go(2);
      }
    } finally {
      this.saving.set(false);
    }
  }

  protected async cancel(): Promise<void> {
    const id = this.pendingId();
    clearDraft();
    if (id) await this.api.cancelConnection(id).catch(() => undefined);
    await this.router.navigateByUrl(this.listPath);
  }

  protected closeText(event: PhotoEventDto): string {
    return event.closesAt
      ? this.transloco.translate('photoDrop.wizard.done.closeAuto', {
          date: formatShort(event.closesAt, this.transloco.getActiveLang()),
        })
      : this.transloco.translate('photoDrop.wizard.done.closeManual');
  }
}
