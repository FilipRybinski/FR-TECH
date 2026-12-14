import {
  ApplicationRef,
  Component,
  computed,
  ElementRef,
  inject,
  signal,
} from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  INBOX_STATUSES,
  inboxItems,
  inboxQueryOptions,
  type InboxStatus,
  NotificationApi,
  NotificationStore,
} from '@myapp/notifications/data-access';
import type { NotificationDto } from '@myapp/shared/util-api-contracts/notification/types';
import { PreferencesStore, SnackbarStore } from '@myapp/shared/state';
import { SkeletonList } from '@myapp/shared/ui';
import { injectInfiniteQuery } from '@tanstack/angular-query';

import { formatInboxDate } from '../format';

const SKELETON_ROWS = 4;

const FILTER_KEYS: Readonly<Record<InboxStatus, string>> = {
  all: 'inbox.filterAll',
  unread: 'inbox.filterUnread',
};

/**
 * /app/notifications: the messages the administration sent to the signed-in
 * user, newest first, with "Wszystkie" / "Nieprzeczytane" and "Pokaż starsze"
 * (cursor paging). Marking a message read goes through the shared store, so
 * the bell's badge and list follow at once.
 */
@Component({
  selector: 'app-inbox-page',
  imports: [SkeletonList, TranslocoDirective],
  templateUrl: './inbox-page.html',
  host: { class: 'flex min-w-0 flex-col gap-4' },
})
export class InboxPage {
  private readonly api = inject(NotificationApi);
  private readonly store = inject(NotificationStore);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);
  private readonly preferences = inject(PreferencesStore);
  private readonly appRef = inject(ApplicationRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly statuses = INBOX_STATUSES;
  protected readonly filterKeys = FILTER_KEYS;
  protected readonly skeletonRows = SKELETON_ROWS;
  protected readonly status = signal<InboxStatus>('all');
  /** Text of the polite live region ("Oznaczono jako przeczytane"). */
  protected readonly announcement = signal<string>('');

  protected readonly inbox = injectInfiniteQuery(() =>
    inboxQueryOptions(this.api, this.status()),
  );
  protected readonly items = computed<NotificationDto[]>(() =>
    inboxItems(this.inbox.data()),
  );
  /** The first page failed (a failed "Pokaż starsze" keeps the loaded list). */
  protected readonly loadFailed = computed(
    () => this.inbox.isError() && this.inbox.data() === undefined,
  );

  protected date(item: NotificationDto): string {
    return formatInboxDate(item.createdAt, this.preferences.language());
  }

  protected select(status: InboxStatus): void {
    this.status.set(status);
  }

  protected retry(): void {
    void this.inbox.refetch();
  }

  protected async markRead(item: NotificationDto): Promise<void> {
    const items = this.items();
    const next = items[items.findIndex((n) => n.id === item.id) + 1];
    this.announcement.set('');
    try {
      await this.store.markReadById(item.id);
    } catch {
      // The store rolled the change back; the item stays unread.
      this.snackbar.error(this.transloco.translate('inbox.markError'));
      return;
    }
    this.announcement.set(this.transloco.translate('inbox.markedRead'));
    // The list is re-rendered first, then the focus moves on (never lost).
    this.appRef.tick();
    this.moveFocus(this.status() === 'unread' ? next?.id : item.id);
  }

  /**
   * After marking: the next item in "Nieprzeczytane" (its action button, else
   * the card), the card itself in "Wszystkie" (its button is gone), the h1
   * when there is nothing left.
   */
  private moveFocus(id: string | undefined): void {
    const root = this.host.nativeElement;
    const target = id
      ? (root.querySelector<HTMLElement>(`[data-inbox-action="${id}"]`) ??
        root.querySelector<HTMLElement>(`[data-inbox-id="${id}"]`))
      : null;
    (target ?? root.querySelector<HTMLElement>('h1'))?.focus();
  }
}
