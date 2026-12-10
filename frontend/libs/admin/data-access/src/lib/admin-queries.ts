import { infiniteQueryOptions, queryOptions } from '@tanstack/angular-query';

import type { AdminApi } from './admin-api';
import type { AdminUserFilter, SentFilter } from './models';

type AdminKey = readonly ['admin'];
type UsersKey = readonly ['admin', 'users', AdminUserFilter];
type CountsKey = readonly ['admin', 'users', 'counts'];
type UserKey = readonly ['admin', 'user', string];
type AuditKey = readonly ['admin', 'user', string, 'audit'];
type SentKey = readonly ['admin', 'sent', SentFilter];
type RecentKey = readonly ['admin', 'sent', 'recent'];
type EmailDeliveriesKey = readonly ['admin', 'email-deliveries'];

/** Cache keys of the admin panel (TanStack Query). */
export const adminQueryKeys: Readonly<{
  all: () => AdminKey;
  users: (filter: AdminUserFilter) => UsersKey;
  counts: () => CountsKey;
  user: (id: string) => UserKey;
  audit: (id: string) => AuditKey;
  sent: (filter: SentFilter) => SentKey;
  recent: () => RecentKey;
  emailDeliveries: () => EmailDeliveriesKey;
}> = {
  all: () => ['admin'],
  users: (filter) => ['admin', 'users', filter],
  counts: () => ['admin', 'users', 'counts'],
  user: (id) => ['admin', 'user', id],
  audit: (id) => ['admin', 'user', id, 'audit'],
  sent: (filter) => ['admin', 'sent', filter],
  recent: () => ['admin', 'sent', 'recent'],
  emailDeliveries: () => ['admin', 'email-deliveries'],
};

const firstPage: string | null = null;

/** The user list, page by page ("Pokaż więcej"). */
export function usersQueryOptions(api: AdminApi, filter: AdminUserFilter) {
  return infiniteQueryOptions({
    queryKey: adminQueryKeys.users(filter),
    queryFn: ({ pageParam }) => api.listUsers(filter, pageParam),
    initialPageParam: firstPage,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** Counters of the tabs (and the "Użytkownicy" badge): one row is enough. */
export function userCountsQueryOptions(api: AdminApi) {
  return queryOptions({
    queryKey: adminQueryKeys.counts(),
    queryFn: async () =>
      (await api.listUsers({ query: '', status: null, role: null }, null, 1))
        .counts,
  });
}

export function userQueryOptions(api: AdminApi, id: string) {
  return queryOptions({
    queryKey: adminQueryKeys.user(id),
    queryFn: () => api.getUser(id),
  });
}

export function auditQueryOptions(api: AdminApi, id: string) {
  return infiniteQueryOptions({
    queryKey: adminQueryKeys.audit(id),
    queryFn: ({ pageParam }) => api.audit(id, pageParam),
    initialPageParam: firstPage,
    getNextPageParam: (page) => page.nextCursor,
  });
}

export function sentQueryOptions(api: AdminApi, filter: SentFilter) {
  return infiniteQueryOptions({
    queryKey: adminQueryKeys.sent(filter),
    queryFn: ({ pageParam }) => api.sent(filter, pageParam),
    initialPageParam: firstPage,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** "Ostatnio wysłane" on the admin dashboard. */
export function recentSentQueryOptions(api: AdminApi) {
  return queryOptions({
    queryKey: adminQueryKeys.recent(),
    queryFn: async () =>
      (await api.sent({ type: null, query: '' }, null, 5)).items,
  });
}

export function emailDeliveriesQueryOptions(api: AdminApi) {
  return queryOptions({
    queryKey: adminQueryKeys.emailDeliveries(),
    queryFn: () => api.emailDeliveries(),
  });
}
