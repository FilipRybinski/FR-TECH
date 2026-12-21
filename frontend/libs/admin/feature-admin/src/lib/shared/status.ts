import type { AdminUserListItemDto } from '@fr-tech/shared/util-api-contracts/identity/types';
import type { SentItemDto } from '@fr-tech/shared/util-api-contracts/notification/types';

/** Badge colour of an account status (tokens). */
export function userStatusClass(
  status: AdminUserListItemDto['status'],
): string {
  switch (status) {
    case 'active':
      return 'bg-success/15 text-success';
    case 'pending':
      return 'bg-warning/15 text-warning';
    case 'blocked':
      return 'bg-destructive/15 text-destructive';
    default:
      return 'bg-muted text-muted-foreground';
  }
}

/** Badge colour of a sent item. */
export function sentStatusClass(status: SentItemDto['status']): string {
  switch (status) {
    case 'active':
    case 'sent':
      return 'bg-success/15 text-success';
    case 'partial':
      return 'bg-warning/15 text-warning';
    case 'failed':
      return 'bg-destructive/15 text-destructive';
    default:
      return 'bg-muted text-muted-foreground';
  }
}
