import { DENIABLE_MODULES } from '@myapp/shared/util-models';
import type * as z from 'zod/mini';

import type {
  adminRoleSchema,
  adminUserListItemSchema,
  adminUserPageSchema,
  adminUserSchema,
  adminUserStatusSchema,
  auditEntrySchema,
  auditPageSchema,
  bulkResultSchema,
  directBatchResultSchema,
  sentItemSchema,
  sentPageSchema,
} from './schemas';

export type AdminRole = z.infer<typeof adminRoleSchema>;
export type AdminUserStatus = z.infer<typeof adminUserStatusSchema>;
export type AdminUserListItem = z.infer<typeof adminUserListItemSchema>;
export type AdminUserPage = z.infer<typeof adminUserPageSchema>;
export type AdminUser = z.infer<typeof adminUserSchema>;
export type AuditEntry = z.infer<typeof auditEntrySchema>;
export type AuditPage = z.infer<typeof auditPageSchema>;
export type BulkResult = z.infer<typeof bulkResultSchema>;
export type SentItem = z.infer<typeof sentItemSchema>;
export type SentPage = z.infer<typeof sentPageSchema>;
export type DirectBatchResult = z.infer<typeof directBatchResultSchema>;

/** Filters of the user list (and of the CSV export). */
export interface AdminUserFilter {
  query: string;
  /** null = everyone except deleted accounts. */
  status: AdminUserStatus | null;
  role: AdminRole | null;
}

export interface BlockUserRequest {
  /** ISO time in UTC; null = indefinitely. */
  until: string | null;
  reason: string | null;
  showReason: boolean;
}

export type BulkAction =
  'confirm-email' | 'block' | 'unblock' | 'delete' | 'restore';

/** Tabs of "Wysłane"; null = everything. */
export type SentType = 'update' | 'admin' | 'direct';

export interface SentFilter {
  type: SentType | null;
  query: string;
}

/** Public notification for everybody (existing endpoint `POST /Notification/announcements`). */
export interface AnnouncementRequest {
  type: 'update' | 'admin';
  title: string;
  text: string;
  link: string | null;
  /** ISO time in UTC; null = no end. */
  expiresAt: string | null;
}

export interface DirectBatchRequest {
  recipientIds: string[];
  title: string;
  text: string;
  link: string | null;
  sendEmail: boolean;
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
