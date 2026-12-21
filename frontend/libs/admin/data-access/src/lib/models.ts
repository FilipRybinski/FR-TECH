import { DENIABLE_MODULES } from '@fr-tech/shared/util-models';
import type { AdminUserListItemDto } from '@fr-tech/shared/util-api-contracts/identity/types';

/** Filters of the user list (and of the CSV export). */
export interface AdminUserFilter {
  query: string;
  /** null = everyone except deleted accounts. */
  status: AdminUserListItemDto['status'] | null;
  role: AdminUserListItemDto['role'] | null;
}

export type BulkAction =
  'confirm-email' | 'block' | 'unblock' | 'delete' | 'restore';

/** Tabs of "Wysłane"; null = everything. */
export type SentType = 'update' | 'admin' | 'direct';

export interface SentFilter {
  type: SentType | null;
  query: string;
}

/** Module keys an administrator can take away (backend ModuleKeys.All). */
export const ADMIN_MODULES: readonly string[] = DENIABLE_MODULES;

/** Limits of the backend validators. */
export const ADMIN_LIMITS: Readonly<{
  title: number;
  text: number;
  reason: number;
  recipients: number;
  bulk: number;
}> = { title: 120, text: 1000, reason: 500, recipients: 500, bulk: 100 };
