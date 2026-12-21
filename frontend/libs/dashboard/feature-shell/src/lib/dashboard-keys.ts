import type { ScopedKey } from '@fr-tech/shared/util-models';

import type dashboardPl from '../i18n/pl.json';

export const DASHBOARD_SCOPE = 'dashboard';
export type DashboardKey = ScopedKey<
  typeof DASHBOARD_SCOPE,
  typeof dashboardPl
>;
