import { queryOptions } from '@tanstack/angular-query';

import type { AccountApi } from './account-api';

type AccountKey = readonly ['account'];
type SessionsKey = readonly ['account', 'sessions'];

/** Cache keys of the account settings (TanStack Query). */
export const accountQueryKeys: Readonly<{
  account: () => AccountKey;
  sessions: () => SessionsKey;
}> = {
  account: () => ['account'],
  sessions: () => ['account', 'sessions'],
};

export function sessionsQueryOptions(api: AccountApi) {
  return queryOptions({
    queryKey: accountQueryKeys.sessions(),
    queryFn: () => api.sessions(),
  });
}

export function accountQueryOptions(api: AccountApi) {
  return queryOptions({
    queryKey: accountQueryKeys.account(),
    queryFn: () => api.account(),
  });
}
