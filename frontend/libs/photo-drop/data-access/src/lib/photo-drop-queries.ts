import { infiniteQueryOptions, queryOptions } from '@tanstack/angular-query';

import type { EventsFilter } from './models';
import type { PhotoDropApi } from './photo-drop-api';

/** Query keys: everything under `['photo-drop']`, invalidated after changes. */
const ALL: readonly ['photo-drop'] = ['photo-drop'];
const firstPage: string | null = null;

export const photoDropKeys = {
  all: ALL,
  events: (status: EventsFilter, q: string): readonly string[] => [
    'photo-drop',
    'events',
    status,
    q,
  ],
  event: (id: string): readonly string[] => ['photo-drop', 'event', id],
};

export function eventsQueryOptions(
  api: PhotoDropApi,
  status: EventsFilter,
  q: string,
) {
  return infiniteQueryOptions({
    queryKey: photoDropKeys.events(status, q),
    queryFn: ({ pageParam }) => api.events(status, q, pageParam),
    initialPageParam: firstPage,
    getNextPageParam: (page) => page.nextCursor,
  });
}

export function eventQueryOptions(api: PhotoDropApi, id: string) {
  return queryOptions({
    queryKey: photoDropKeys.event(id),
    queryFn: () => api.event(id),
  });
}

/** The owner's gallery: all uploads, a page (24) at a time by cursor. */
export function uploadsQueryOptions(api: PhotoDropApi, id: string) {
  return infiniteQueryOptions({
    queryKey: [...photoDropKeys.event(id), 'uploads'],
    queryFn: ({ pageParam }) => api.uploads(id, pageParam),
    initialPageParam: firstPage,
    getNextPageParam: (page) => page.nextCursor,
  });
}

export function statsQueryOptions(api: PhotoDropApi, id: string) {
  return queryOptions({
    queryKey: [...photoDropKeys.event(id), 'stats'],
    queryFn: () => api.stats(id),
  });
}

export function providersQueryOptions(api: PhotoDropApi) {
  return queryOptions({
    queryKey: ['photo-drop', 'providers'],
    queryFn: () => api.providers(),
    staleTime: 5 * 60_000,
  });
}

/** Dashboard tile: the backend caches it for 60 s. */
export function summaryQueryOptions(api: PhotoDropApi) {
  return queryOptions({
    queryKey: ['photo-drop', 'summary'],
    queryFn: () => api.summary(),
    staleTime: 60_000,
  });
}
