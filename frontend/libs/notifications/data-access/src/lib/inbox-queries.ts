import type {
  NotificationDto,
  NotificationPageDto,
} from '@fr-tech/shared/util-api-contracts/notification/types';
import {
  infiniteQueryOptions,
  type InfiniteData,
} from '@tanstack/angular-query';

import type { InboxStatus } from './models';
import type { NotificationApi } from './notification-api';

type InboxAllKey = readonly ['notifications', 'inbox'];
type InboxKey = readonly ['notifications', 'inbox', InboxStatus];

/**
 * Cache keys of the inbox view. They live under `['notifications']`, so the
 * bell's "refresh" and SSE invalidation reach them too.
 */
export const inboxQueryKeys: Readonly<{
  all: () => InboxAllKey;
  status: (status: InboxStatus) => InboxKey;
}> = {
  all: () => ['notifications', 'inbox'],
  status: (status) => ['notifications', 'inbox', status],
};

const firstPage: string | null = null;

/** Cached shape of one inbox filter: the loaded pages, newest first. */
export type InboxData = InfiniteData<NotificationPageDto, unknown>;

/** The inbox of the signed-in user, page by page ("Pokaż starsze"). */
export function inboxQueryOptions(api: NotificationApi, status: InboxStatus) {
  return infiniteQueryOptions({
    queryKey: inboxQueryKeys.status(status),
    queryFn: ({ pageParam }) => api.listInbox(status, pageParam),
    initialPageParam: firstPage,
    getNextPageParam: (page) => page.nextCursor ?? null,
  });
}

/** The loaded items of one cached inbox filter, flattened. */
export function inboxItems(data: InboxData | undefined): NotificationDto[] {
  return data?.pages.flatMap((page) => page.items) ?? [];
}

/** Applies `change` to every item of every loaded page; the page structure stays. */
export function mapInbox(
  data: InboxData,
  change: (items: NotificationDto[]) => NotificationDto[],
): InboxData {
  return {
    ...data,
    pages: data.pages.map((page) => ({ ...page, items: change(page.items) })),
  };
}
