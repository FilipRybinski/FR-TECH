import { queryOptions } from '@tanstack/angular-query';

import type { AccountApi } from './account-api';

type AccountKey = readonly ['account'];
type SessionsKey = readonly ['account', 'sessions'];
type TwoFactorDisableKey = readonly ['account', 'twoFactorDisable'];
type TrustedBrowsersKey = readonly ['account', 'trustedBrowsers'];

/** Cache keys of the account settings (TanStack Query). */
export const accountQueryKeys: Readonly<{
  account: () => AccountKey;
  sessions: () => SessionsKey;
  twoFactorDisable: () => TwoFactorDisableKey;
  trustedBrowsers: () => TrustedBrowsersKey;
}> = {
  account: () => ['account'],
  sessions: () => ['account', 'sessions'],
  twoFactorDisable: () => ['account', 'twoFactorDisable'],
  trustedBrowsers: () => ['account', 'trustedBrowsers'],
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

/** The waiting request to switch two-step verification off: the banner of every session reads it. */
export function twoFactorDisableQueryOptions(api: AccountApi) {
  return queryOptions({
    queryKey: accountQueryKeys.twoFactorDisable(),
    queryFn: () => api.twoFactorDisable(),
  });
}

export function trustedBrowsersQueryOptions(api: AccountApi) {
  return queryOptions({
    queryKey: accountQueryKeys.trustedBrowsers(),
    queryFn: () => api.trustedBrowsers(),
  });
}
