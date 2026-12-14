import {
  ApplicationRef,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCheck,
  lucideEye,
  lucideMail,
  lucideMegaphone,
  lucideSparkles,
  lucideTrash2,
} from '@ng-icons/lucide';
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
import { injectInfiniteQuery } from '@tanstack/angular-query';
import { ZardSkeletonComponent } from '@zard/components/skeleton';

import { formatInboxDate, type InboxKind, inboxKind } from '../format';

/** Card-shaped placeholders while the first page loads. */
const SKELETON_ROWS: readonly number[] = [0, 1, 2, 3];

/** "Cofnij" stays this long (paused while the pointer or focus is on it). */
const UNDO_VISIBLE_MS = 10_000;

const FILTER_KEYS: Readonly<Record<InboxStatus, string>> = {
  all: 'inbox.filterAll',
  unread: 'inbox.filterUnread',
};

const KIND_KEYS: Readonly<Record<InboxKind, string>> = {
  update: 'inbox.kindUpdate',
  announcement: 'inbox.kindAnnouncement',
  message: 'inbox.kindMessage',
};

const KIND_ICONS: Readonly<Record<InboxKind, string>> = {
  update: 'lucideSparkles',
  announcement: 'lucideMegaphone',
  message: 'lucideMail',
};

/**
 * /app/notifications: the same notifications as the bell (updates,
 * announcements and administrator messages), newest first, with "Wszystkie" /
 * "Nieprzeczytane" and "Pokaż starsze" (cursor paging). Each card names its
 * kind in words (plus an icon). Marking one read or deleting it (for this
 * account only, with "Cofnij") goes through the shared store, so the bell's
 * badge and list follow at once.
 */
@Component({
  selector: 'app-inbox-page',
  imports: [ZardSkeletonComponent, TranslocoDirective, NgIcon],
  viewProviders: [
    provideIcons({
      lucideCheck,
      lucideEye,
      lucideMail,
      lucideMegaphone,
      lucideSparkles,
      lucideTrash2,
    }),
  ],
  templateUrl: './inbox-page.html',
  host: { class: 'flex min-w-0 flex-col gap-4' },
})
export class InboxPage {
  private readonly api = inject(NotificationApi);
  protected readonly store = inject(NotificationStore);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);
  private readonly preferences = inject(PreferencesStore);
  private readonly appRef = inject(ApplicationRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly statuses = INBOX_STATUSES;
  protected readonly filterKeys = FILTER_KEYS;
  protected readonly kindKeys = KIND_KEYS;
  protected readonly kindIcons = KIND_ICONS;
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

  private undoTimer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    // The unread view can run empty while older unread messages exist on the
    // server (everything loaded was marked read): fetch on, never loop on an error.
    effect(() => {
      const query = this.inbox;
      if (
        !query.isPending() &&
        !query.isFetching() &&
        !query.isFetchNextPageError() &&
        query.hasNextPage() &&
        this.items().length === 0
      ) {
        untracked(() => void query.fetchNextPage());
      }
    });
    // "Cofnij" disappears by itself.
    effect((onCleanup) => {
      if (!this.store.lastRemoved()) return;
      untracked(() => this.resumeUndoTimer());
      onCleanup(() => this.pauseUndoTimer());
    });
    inject(DestroyRef).onDestroy(() => {
      this.pauseUndoTimer();
      this.store.clearUndo();
    });
  }

  protected kind(item: NotificationDto): InboxKind {
    return inboxKind(item);
  }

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
    this.announcement.set('');
    // Focus first (the clicked button goes away with the optimistic patch).
    const stays = this.status() === 'all';
    this.moveFocus(this.neighbour(item, stays), stays);
    try {
      await this.store.markReadById(item.id);
    } catch {
      // The store rolled the change back; the item stays unread.
      this.snackbar.error(this.transloco.translate('inbox.markError'));
      await this.focusAfterRender(`[data-inbox-action="${item.id}"]`);
      return;
    }
    this.announcement.set(this.transloco.translate('inbox.markedRead'));
  }

  /** The trash button: hides the message for this account, "Cofnij" brings it back. */
  protected async remove(item: NotificationDto): Promise<void> {
    this.announcement.set('');
    this.moveFocus(this.neighbour(item, false));
    try {
      await this.store.removeById(item.id);
    } catch {
      this.snackbar.error(this.transloco.translate('inbox.removeError'));
      await this.focusAfterRender(`[data-inbox-delete="${item.id}"]`);
    }
  }

  /** "Cofnij": the card returns in its place (the lists are fetched again). */
  protected async undo(ids: readonly string[]): Promise<void> {
    this.pauseUndoTimer();
    try {
      await this.store.undoRemove();
    } catch {
      // The failed request already showed the error snackbar.
      return;
    }
    this.announcement.set(this.transloco.translate('inbox.undone'));
    const [id] = ids;
    if (id) await this.focusAfterRender(`[data-inbox-id="${id}"]`);
  }

  protected pauseUndoTimer(): void {
    clearTimeout(this.undoTimer);
    this.undoTimer = undefined;
  }

  protected resumeUndoTimer(): void {
    this.pauseUndoTimer();
    if (!this.store.lastRemoved()) return;
    this.undoTimer = setTimeout(() => this.store.clearUndo(), UNDO_VISIBLE_MS);
  }

  /**
   * Where the focus goes when `item` changes or disappears: the card itself
   * when it stays (`stays`), else the next card, else the previous one, else
   * nothing (the heading).
   */
  private neighbour(item: NotificationDto, stays: boolean): string | undefined {
    if (stays) return item.id;
    const items = this.items();
    const index = items.findIndex((n) => n.id === item.id);
    return (items[index + 1] ?? items[index - 1])?.id;
  }

  /**
   * The action button of a card (`cardOnly`: the card itself, for a card
   * whose button is about to go), else the card, else the h1 when there is
   * nothing left.
   */
  private moveFocus(id: string | undefined, cardOnly = false): void {
    const root = this.host.nativeElement;
    const card = id
      ? root.querySelector<HTMLElement>(`[data-inbox-id="${id}"]`)
      : null;
    const action =
      id && !cardOnly
        ? root.querySelector<HTMLElement>(`[data-inbox-action="${id}"]`)
        : null;
    const target = action ?? card;
    (target ?? root.querySelector<HTMLElement>('h1'))?.focus();
  }

  /**
   * Focuses `selector` once the list shows it again (after a rollback or an
   * undo the query result reaches the template a moment later).
   */
  private async focusAfterRender(selector: string): Promise<void> {
    for (const wait of [0, 40, 120, 300]) {
      await new Promise((resolve) => setTimeout(resolve, wait));
      this.appRef.tick();
      const all =
        this.host.nativeElement.querySelectorAll<HTMLElement>(selector);
      const target = all[all.length - 1];
      if (target) {
        target.focus();
        return;
      }
    }
  }
}
