import { infiniteQueryOptions, queryOptions } from '@tanstack/angular-query';

import type { PhotoDropApi } from './photo-drop-api';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

/** Query keys: everything under `['photo-drop']`, invalidated after changes. */
const ALL: readonly ['photo-drop'] = ['photo-drop'];
const firstPage: string | null = null;

export const photoDropKeys = {
  all: ALL,
  events: (status: PhotoEventDto['status'], q: string): readonly string[] => [
    'photo-drop',
    'events',
    status,
    q,
  ],
  event: (id: string): readonly string[] => ['photo-drop', 'event', id],
};

export function eventsQueryOptions(
  api: PhotoDropApi,
  status: PhotoEventDto['status'],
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

export function uploadsQueryOptions(api: PhotoDropApi, id: string) {
  return queryOptions({
    queryKey: [...photoDropKeys.event(id), 'uploads'],
    queryFn: () => api.uploads(id, null),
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
