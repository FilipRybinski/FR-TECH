import { HttpClient, type HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { API_BASE_URL, apiUrl, errorToast } from '@fr-tech/shared/util-config';
import type {
  NotificationDto,
  NotificationPageDto,
} from '@fr-tech/shared/util-api-contracts/notification/types';
import {
  zDeletedIdsDto,
  zNotificationDto,
  zNotificationPageDto,
  zUnreadCountDto,
} from '@fr-tech/shared/util-api-contracts/notification/zod';
import { firstValueFrom } from 'rxjs';
import * as z from 'zod/mini';

import type { InboxStatus, NotificationFilter } from './models';

/** Size of the list in the dropdown (the backend allows at most 50). */
const PAGE_SIZE = 50;

/** The bulk restore endpoint takes at most this many ids (same limit as the server). */
const MAX_BULK_IDS = 500;

/** Size of one page of the inbox view. */
const INBOX_PAGE_SIZE = 20;

/**
 * Loading the list happens in the background (app start, opening the bell):
 * the bell shows its own empty state instead of a snackbar. Actions the user
 * clicks (read, delete, undo) report failures in the snackbar (default).
 */
const BACKGROUND: HttpContext = errorToast('none');

/** HTTP client of the Notification service (through the Gateway), responses parsed with Zod. */
@Service()
export class NotificationApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  /** Public notifications (guests). */
  async listPublic(): Promise<NotificationDto[]> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Notification/public'), {
        context: BACKGROUND,
      }),
    );
    return z.array(zNotificationDto).parse(body);
  }

  /**
   * Public and personal notifications of the signed-in user, newest first:
   * one page, the next one from `cursor` (the previous page's `nextCursor`).
   */
  async list(cursor?: string): Promise<NotificationPageDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Notification'), {
        params: cursor
          ? { filter: 'all', limit: PAGE_SIZE, cursor }
          : { filter: 'all', limit: PAGE_SIZE },
        context: BACKGROUND,
      }),
    );
    return zNotificationPageDto.parse(body);
  }

  /**
   * The inbox (`/app/notifications`): messages the administration sent to the
   * user, newest first, one page; the next one from `cursor`. The page shows
   * its own error state (retry), so there is no snackbar.
   */
  async listInbox(
    status: InboxStatus,
    cursor?: string | null,
  ): Promise<NotificationPageDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Notification/inbox'), {
        params: cursor
          ? { status, limit: INBOX_PAGE_SIZE, cursor }
          : { status, limit: INBOX_PAGE_SIZE },
        context: BACKGROUND,
      }),
    );
    return zNotificationPageDto.parse(body);
  }

  async unreadCount(): Promise<number> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Notification/unread-count'), {
        context: BACKGROUND,
      }),
    );
    return zUnreadCountDto.parse(body).count;
  }

  /** `ownError`: the caller reports a failure itself (no global snackbar). */
  async markRead(id: string, ownError = false): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url(`Notification/${id}/read`), null, {
        context: ownError ? BACKGROUND : undefined,
      }),
    );
  }

  async markAllRead(filter: NotificationFilter): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url('Notification/read-all'), null, {
        params: { filter },
      }),
    );
  }

  /** `ownError`: the caller reports a failure itself (no global snackbar). */
  async remove(id: string, ownError = false): Promise<void> {
    await firstValueFrom(
      this.http.delete<unknown>(this.url(`Notification/${id}`), {
        context: ownError ? BACKGROUND : undefined,
      }),
    );
  }

  /** Deletes every notification of the tab; returns their ids for "Cofnij". */
  async removeAll(filter: NotificationFilter): Promise<string[]> {
    const body = await firstValueFrom(
      this.http.delete<unknown>(this.url('Notification'), {
        params: { filter },
      }),
    );
    return zDeletedIdsDto.parse(body).deletedIds;
  }

  /**
   * "Cofnij": brings back deleted notifications. One id uses the single
   * endpoint (404 for an id that is gone), several the bulk one, which takes
   * at most `MAX_BULK_IDS` ids: a longer list goes in several requests.
   */
  async restore(ids: readonly string[], ownError = false): Promise<void> {
    const context = ownError ? BACKGROUND : undefined;
    const [only] = ids;
    if (ids.length === 1 && only) {
      await firstValueFrom(
        this.http.post<unknown>(
          this.url(`Notification/${only}/restore`),
          null,
          {
            context,
          },
        ),
      );
      return;
    }
    for (let start = 0; start < ids.length; start += MAX_BULK_IDS) {
      await firstValueFrom(
        this.http.post<unknown>(
          this.url('Notification/restore'),
          { ids: ids.slice(start, start + MAX_BULK_IDS) },
          { context },
        ),
      );
    }
  }

  private url(path: string): string {
    return apiUrl(this.baseUrl, path);
  }
}
