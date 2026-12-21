import { Component, computed, inject, input, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { PhotoDropApi, photoDropKeys } from '@fr-tech/photo-drop/data-access';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';
import { apiErrorCode } from '@fr-tech/shared/util-config';
import { QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { switchVariants } from '@zard/components/switch';
import { mergeClasses } from '@zard/utils/merge-classes';

import type { PhotoDropKey } from '../photo-drop-keys';
import { formatWarsaw } from '../shared/format';

/** One line of the status region: a message key and the date it shows. */
interface Line {
  key: PhotoDropKey;
  date?: string;
}

type Failure = 'conflict' | 'archived' | 'failed';

/** What the reminder lasts for: 24 h (HANDOFF "Zmiany kontraktu" 2026-12-14). */
const LEAD_MS = 24 * 60 * 60 * 1000;

const TRACK = mergeClasses(
  switchVariants(),
  'after:-inset-y-[15px] aria-disabled:cursor-not-allowed aria-disabled:opacity-50',
);
const THUMB =
  'pointer-events-none block size-4 rounded-full bg-background ring-0 transition-transform data-[state=checked]:translate-x-[calc(100%-2px)] data-[state=unchecked]:translate-x-0 dark:data-[state=checked]:bg-primary-foreground dark:data-[state=unchecked]:bg-foreground';

/**
 * "Przypomnij mi e-mailem 24 h przed końcem zbiórki" (rules card of the
 * event page): a switch bound to the last confirmed server state. A change is
 * always an explicit click or key press, the server's answer replaces the
 * state, and nothing is inferred from the clock except the wording
 * ("scheduled" / "soon"); `sent` is read from the DTO only.
 */
@Component({
  selector: 'app-end-reminder-row',
  imports: [TranslocoDirective, ZardButtonComponent],
  templateUrl: './end-reminder-row.html',
  host: { class: 'block' },
})
export class EndReminderRow {
  private readonly api = inject(PhotoDropApi);
  private readonly queryClient = inject(QueryClient);
  private readonly transloco = inject(TranslocoService);

  readonly event = input.required<PhotoEventDto>();

  protected readonly track = TRACK;
  protected readonly thumb = THUMB;

  protected readonly pending = signal(false);
  /** The last request failed or conflicted: the state is re-read before the next change. */
  protected readonly stale = signal(false);
  protected readonly failure = signal<Failure | null>(null);
  protected readonly switchedOff = signal(false);

  private readonly lang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  private readonly reminder = computed(() => this.event().endReminder);
  protected readonly enabled = computed(() => this.reminder().enabled);
  protected readonly sent = computed(
    () => this.reminder().status === 'sent' || this.reminder().sentAt !== null,
  );

  /** Moment of the render and of every new DTO (the DTO, not a timer, drives the page). */
  private readonly now = computed(() => {
    this.event();
    return Date.now();
  });

  private readonly closesInFuture = computed(() => {
    const closesAt = this.event().closesAt;
    return closesAt !== null && Date.parse(closesAt) > this.now();
  });

  /** The switch can change: an active collection with a future end, or any non-archived one to switch off. */
  protected readonly changeable = computed(() => {
    const status = this.event().status;
    if (status === 'archived' || this.sent()) return false;
    if (this.enabled()) return true;
    return status === 'active' && this.closesInFuture();
  });

  protected readonly inert = computed(
    () => !this.changeable() || this.pending() || this.stale(),
  );

  protected readonly lines = computed<Line[]>(() => {
    const lang = this.lang();
    const reminder = this.reminder();
    if (this.pending()) return [{ key: 'photoDrop.detail.endReminder.saving' }];
    if (this.sent()) {
      return [
        {
          key: 'photoDrop.detail.endReminder.sent',
          date: reminder.sentAt ? formatWarsaw(reminder.sentAt, lang) : '',
        },
        { key: 'photoDrop.detail.endReminder.once' },
      ];
    }
    if (this.enabled()) {
      const at = reminder.scheduledFor;
      return at && Date.parse(at) > this.now()
        ? [
            {
              key: 'photoDrop.detail.endReminder.scheduled',
              date: formatWarsaw(at, lang),
            },
          ]
        : [{ key: 'photoDrop.detail.endReminder.soon' }];
    }
    if (!this.changeable())
      return [{ key: 'photoDrop.detail.endReminder.unavailable' }];
    if (this.switchedOff())
      return [{ key: 'photoDrop.detail.endReminder.off' }];
    const closesAt = this.event().closesAt;
    return closesAt && Date.parse(closesAt) - this.now() < LEAD_MS
      ? [{ key: 'photoDrop.detail.endReminder.late' }]
      : [];
  });

  protected readonly failureKey = computed<PhotoDropKey | null>(() => {
    switch (this.failure()) {
      case 'conflict':
        return 'photoDrop.detail.endReminder.conflict';
      case 'archived':
        return 'photoDrop.errors.EVENT_ARCHIVED';
      case 'failed':
        return 'photoDrop.detail.endReminder.failed';
      default:
        return null;
    }
  });

  protected readonly describedBy = computed(() =>
    this.failure()
      ? 'pd-end-reminder-note pd-end-reminder-status pd-end-reminder-error'
      : 'pd-end-reminder-note pd-end-reminder-status',
  );

  protected async toggle(): Promise<void> {
    if (this.inert()) return;
    const next = !this.enabled();
    const id = this.event().id;
    this.pending.set(true);
    this.failure.set(null);
    this.switchedOff.set(false);
    try {
      const updated = await this.api.setEndReminder(id, next);
      this.queryClient.setQueryData(photoDropKeys.event(updated.id), updated);
      void this.queryClient.invalidateQueries({ queryKey: photoDropKeys.all });
      this.switchedOff.set(!next);
    } catch (error) {
      await this.fail(error);
    } finally {
      this.pending.set(false);
    }
  }

  /** "Odśwież ustawienie": re-reads the collection, then the switch works again. */
  protected async refresh(): Promise<void> {
    this.pending.set(true);
    try {
      await this.queryClient.refetchQueries(
        { queryKey: photoDropKeys.event(this.event().id), exact: true },
        { throwOnError: true },
      );
      this.stale.set(false);
      this.failure.set(null);
    } catch {
      this.failure.set('failed');
    } finally {
      this.pending.set(false);
    }
  }

  private async fail(error: unknown): Promise<void> {
    const code = apiErrorCode(error);
    this.stale.set(true);
    if (code === 'END_REMINDER_UNAVAILABLE' || code === 'EVENT_ARCHIVED') {
      this.failure.set(code === 'EVENT_ARCHIVED' ? 'archived' : 'conflict');
      try {
        await this.queryClient.refetchQueries(
          { queryKey: photoDropKeys.event(this.event().id), exact: true },
          { throwOnError: true },
        );
        this.stale.set(false);
      } catch {
        // the failed refresh keeps the switch locked; the retry button stays
      }
      return;
    }
    this.failure.set('failed');
  }
}
