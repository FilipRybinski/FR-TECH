import { SkeletonPage } from '@fr-tech/shared/ui';
import { EventLoadError } from '../shared/event-load-error';
import { PhotoDropBack } from '../shared/photo-drop-back';
import {
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  signal,
  untracked,
  type OnDestroy,
} from '@angular/core';
import { form, validateStandardSchema } from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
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
  toRequest,
} from '../event-form/event-form-model';
import { EventInfoFields } from '../event-form/event-info-fields';
import { EventRulesFields } from '../event-form/event-rules-fields';
import type { PhotoDropKey } from '../photo-drop-keys';
import { errorKey } from '../shared/errors';
import { formatEventDate, formatLongDateTime } from '../shared/format';
import { CARD } from '../shared/styles';
import { WizardPreview } from '../wizard/wizard-preview';
import { AccessSection } from './access-section';
import { ConfirmDialog } from './confirm-dialog';
import { DriveSection, driveState } from './drive-section';
import {
  type Change,
  diffEvent,
  type DiffValue,
  hasHeavy,
  initialPinMode,
  type PinMode,
} from './edit-diff';
import { type HasUnsavedChanges, warnBeforeUnload } from './unsaved-guard';

type SectionId = 'event' | 'drive' | 'rules' | 'access';
const SECTIONS: readonly SectionId[] = ['event', 'drive', 'rules', 'access'];

interface Problem {
  anchor: string;
  key: PhotoDropKey;
}

/** /app/photo-drop/:eventId/edit: four sections, review of heavy changes, one save bar. */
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
    AccessSection,
    DriveSection,
    ConfirmDialog,
    WizardPreview,
  ],
  templateUrl: './event-edit-page.html',
  host: { class: 'flex flex-col gap-6 pb-24' },
})
export class EventEditPage implements HasUnsavedChanges, OnDestroy {
  private readonly api = inject(PhotoDropApi);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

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
  protected readonly pinMode = signal<PinMode>('none');
  protected readonly saving = signal(false);
  protected readonly tried = signal(false);
  protected readonly submitError = signal<PhotoDropKey | null>(null);
  protected readonly saved = signal(false);
  protected readonly reviewOpen = signal(false);
  protected readonly rotateOpen = signal(false);
  protected readonly leaveOpen = signal(false);
  protected readonly busy = signal(false);
  private leaveResolve: ((leave: boolean) => void) | null = null;
  private loaded = false;
  private readonly beforeUnload = warnBeforeUnload(() => this.dirty());

  protected readonly card = CARD;
  protected readonly base = APP_PATHS.photoDrop;
  protected readonly sections = SECTIONS;
  protected readonly hasPin = computed(
    () => this.event.data()?.rules.requiresPin ?? false,
  );
  protected readonly lost = computed(() => {
    const e = this.event.data();
    return e ? driveState(e) === 'lost' : false;
  });
  /** A closed or archived collection, or one that lost its drive, cannot take a new cover. */
  protected readonly coverLocked = computed(() => {
    const e = this.event.data();
    if (!e) return null;
    return e.status !== 'active' || driveState(e) !== 'ok'
      ? this.transloco.translate('photoDrop.edit.event.coverLocked')
      : null;
  });
  protected readonly existingCover = computed(() => {
    const e = this.event.data();
    return e?.hasCover && e.status === 'active'
      ? this.api.coverUrl(e.code)
      : null;
  });
  protected readonly changes = computed<Change[]>(() => {
    const e = this.event.data();
    if (!e || !this.loaded_()) return [];
    return diffEvent({
      event: e,
      model: this.effectiveModel(),
      pinMode: this.pinMode(),
      newCover: this.cover() !== null,
      removeCover: this.removeCover(),
    });
  });
  protected readonly heavy = computed(() => hasHeavy(this.changes()));
  protected readonly pastClose = computed(
    () => this.tried() && closesAtInPast(this.model()),
  );
  protected readonly noPin = computed(() => {
    const mode = this.pinMode();
    return (
      this.tried() &&
      (mode === 'set' || mode === 'require') &&
      !this.model().pin.trim()
    );
  });
  protected readonly problems = computed<Problem[]>(() => {
    if (!this.tried()) return [];
    const list: Problem[] = [];
    if (this.form.name().invalid())
      list.push({
        anchor: 'pd-name',
        key: 'photoDrop.wizard.event.required',
      });
    if (this.pastClose())
      list.push({
        anchor: 'pd-closes',
        key: 'photoDrop.wizard.rules.closesAtPast',
      });
    if (this.noPin() || this.form.pin().invalid())
      list.push({
        anchor: 'pd-pin',
        key: 'photoDrop.wizard.rules.pinInvalid',
      });
    return list;
  });
  private readonly loaded_ = signal(false);

  constructor() {
    effect(() => {
      const e = this.event.data();
      if (e && !this.loaded) {
        this.loaded = true;
        untracked(() => {
          this.model.set(eventFormFrom(e));
          this.pinMode.set(initialPinMode(e));
          this.loaded_.set(true);
        });
      }
    });
    effect(() => {
      // The PIN field is only for a new PIN: leaving that mode drops what was typed.
      const mode = this.pinMode();
      if (mode !== 'set' && mode !== 'require')
        untracked(() => {
          if (this.model().pin) this.model.update((m) => ({ ...m, pin: '' }));
        });
    });
    window.addEventListener('beforeunload', this.beforeUnload);
  }

  ngOnDestroy(): void {
    window.removeEventListener('beforeunload', this.beforeUnload);
  }

  /** The form with `requirePin` taken from the PIN mode. */
  private effectiveModel() {
    const mode = this.pinMode();
    return {
      ...this.model(),
      requirePin: mode === 'keep' || mode === 'set' || mode === 'require',
    };
  }

  dirty(): boolean {
    return !this.saved() && this.changes().length > 0;
  }

  confirmLeave(): Promise<boolean> {
    this.leaveOpen.set(true);
    return new Promise((resolve) => {
      this.leaveResolve = resolve;
    });
  }

  protected answerLeave(leave: boolean): void {
    this.leaveOpen.set(false);
    this.leaveResolve?.(leave);
    this.leaveResolve = null;
  }

  protected focusSection(id: SectionId): void {
    const heading = this.host.nativeElement.querySelector<HTMLElement>(
      `#pd-section-${id}`,
    );
    heading?.scrollIntoView({ block: 'start' });
    heading?.focus();
  }

  protected focusField(id: string): void {
    this.host.nativeElement.querySelector<HTMLElement>(`#${id}`)?.focus();
  }

  /** The text of a changed value for the review ("Było / Jest"). */
  protected show(change: Change, value: DiffValue): string {
    const t = (key: string): string => this.transloco.translate(key);
    const lang = this.transloco.getActiveLang();
    if (value === null || value === '')
      return t(`photoDrop.edit.value.${change.field}.empty`);
    switch (change.field) {
      case 'closesAt':
        return formatLongDateTime(String(value), lang);
      case 'eventDate':
        return formatEventDate(String(value), lang) ?? '';
      case 'guestNameMode':
        return t(
          `photoDrop.wizard.rules.name${String(value).charAt(0).toUpperCase()}${String(value).slice(1)}`,
        );
      case 'limit':
        return this.transloco.translate('photoDrop.edit.value.limit.some', {
          count: Number(value),
        });
      case 'allowVideos':
      case 'notifyOwner':
      case 'cover':
      case 'pin':
        return change.effect === 'pinNew' && value === true
          ? t('photoDrop.edit.value.pin.changed')
          : t(`photoDrop.edit.value.${change.field}.${String(value)}`);
      default:
        return String(value);
    }
  }

  protected async requestSave(): Promise<void> {
    this.tried.set(true);
    this.form.name().markAsTouched();
    if (
      this.form().invalid() ||
      closesAtInPast(this.model()) ||
      this.noPin() ||
      this.changes().length === 0
    ) {
      const first = this.problems()[0];
      if (first) this.focusField(first.anchor);
      return;
    }
    if (this.heavy()) this.reviewOpen.set(true);
    else await this.save();
  }

  protected async save(): Promise<void> {
    this.reviewOpen.set(false);
    const e = this.event.data();
    if (!e) return;
    this.saving.set(true);
    this.submitError.set(null);
    const id = this.eventId();
    let updated = e;
    try {
      if (this.changes().some((c) => c.field !== 'cover')) {
        updated = await this.api.updateEvent(
          id,
          toRequest(this.effectiveModel(), this.hasPin()),
        );
        this.queryClient.setQueryData(photoDropKeys.event(id), updated);
        this.model.set(eventFormFrom(updated));
        this.pinMode.set(initialPinMode(updated));
      }
      const cover = this.cover();
      if (cover) updated = await this.api.setCover(id, cover);
      else if (this.removeCover() && updated.hasCover)
        updated = await this.api.removeCover(id);
      this.cover.set(null);
      this.removeCover.set(false);
      this.queryClient.setQueryData(photoDropKeys.event(id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.tried.set(false);
      this.saved.set(true);
      queueMicrotask(() => {
        this.saved.set(true);
        this.host.nativeElement
          .querySelector<HTMLElement>('#pd-saved')
          ?.focus();
      });
      setTimeout(() => this.saved.set(false), 6000);
    } catch (error) {
      // The fields already saved stay saved; only what failed is still a change.
      this.submitError.set(errorKey(error));
    } finally {
      this.saving.set(false);
    }
  }

  protected discard(): void {
    const e = this.event.data();
    if (!e) return;
    this.model.set(eventFormFrom(e));
    this.pinMode.set(initialPinMode(e));
    this.cover.set(null);
    this.removeCover.set(false);
    this.tried.set(false);
    this.submitError.set(null);
  }

  protected async restore(): Promise<void> {
    this.busy.set(true);
    try {
      const updated = await this.api.restore(this.eventId());
      this.queryClient.setQueryData(photoDropKeys.event(updated.id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.snackbar.success(
        this.transloco.translate('photoDrop.detail.restoredToast'),
      );
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    } finally {
      this.busy.set(false);
    }
  }

  protected async rotate(): Promise<void> {
    this.busy.set(true);
    try {
      const updated = await this.api.rotateCode(this.eventId());
      this.queryClient.setQueryData(photoDropKeys.event(updated.id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.rotateOpen.set(false);
      this.snackbar.success(
        this.transloco.translate('photoDrop.share.rotated'),
        this.transloco.translate('photoDrop.share.rotatedText'),
      );
    } catch (error) {
      this.snackbar.error(this.transloco.translate(errorKey(error)));
    } finally {
      this.busy.set(false);
    }
  }
}
