import { PhotoDropBack } from '../shared/photo-drop-back';
import { DOCUMENT } from '@angular/common';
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
import { ZardInputComponent } from '@zard/components/input';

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
import { ShareActions } from '../shared/share-actions';
import { WizardPreview } from './wizard-preview';
import { Qr } from '@fr-tech/photo-drop/ui';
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

const STEPS: readonly { step: Step; label: PhotoDropKey }[] = [
  { step: 1, label: 'photoDrop.wizard.steps.event' },
  { step: 2, label: 'photoDrop.wizard.steps.cloud' },
  { step: 3, label: 'photoDrop.wizard.steps.rules' },
  { step: 4, label: 'photoDrop.wizard.steps.share' },
];

const COPIED_MS = 2000;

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
    WizardPreview,
    Qr,
    ZardInputComponent,
  ],
  templateUrl: './wizard-page.html',
  host: { class: '@container flex flex-col gap-6' },
})
export class WizardPage {
  private readonly api = inject(PhotoDropApi);
  private readonly router = inject(Router);
  private readonly queryClient = inject(QueryClient);
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);
  private readonly actions = inject(ShareActions);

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
  protected readonly copied = signal(false);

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
    this.focusHeading();
  }

  private focusId(id: string): void {
    setTimeout(() => this.document.getElementById(id)?.focus());
  }

  private focusHeading(): void {
    this.focusId('pd-step-heading');
  }

  protected toCloud(): void {
    this.form.name().markAsTouched();
    this.form.organizerLabel().markAsTouched();
    this.form.greeting().markAsTouched();
    // The focus goes to the first field with an error (P6).
    if (this.form.name().invalid()) return this.focusId('pd-name');
    if (this.form.organizerLabel().invalid()) return this.focusId('pd-org');
    if (this.form.greeting().invalid()) return this.focusId('pd-greeting');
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
    if (!pendingId) return;
    if (closesAtInPast(model)) return this.focusId('pd-closes');
    if (pinMissing(model, false) || this.form.pin().invalid())
      return this.focusId('pd-pin');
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
      this.focusHeading();
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
    } catch (error) {
      const key = errorKey(error);
      this.submitError.set(
        key === 'photoDrop.errors.generic'
          ? 'photoDrop.wizard.rules.createError'
          : key,
      );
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
    const lang = this.transloco.getActiveLang();
    const text = event.closesAt
      ? this.transloco.translate('photoDrop.wizard.done.closeAuto', {
          date: formatShort(event.closesAt, lang),
        })
      : this.transloco.translate('photoDrop.wizard.done.closeManual');
    return event.rules.requiresPin
      ? `${text} · ${this.transloco.translate('photoDrop.wizard.done.pinOn')}`
      : text;
  }

  protected providerPath(event: PhotoEventDto): string {
    const storage = event.storage;
    if (!storage) return '';
    return `${this.transloco.translate(`photoDrop.providers.${storage.provider}`)} / ${storage.folder.name}`;
  }

  protected selectAll(event: Event): void {
    if (event.target instanceof HTMLInputElement) event.target.select();
  }

  protected async copy(url: string): Promise<void> {
    if (await this.actions.copy(url)) {
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), COPIED_MS);
    }
  }

  protected png(event: PhotoEventDto): Promise<void> {
    return this.actions.downloadPng(event.guestUrl, event.name);
  }
}
