import * as z from 'zod/mini';

/*
 * Contracts of the admin panel (HANDOFF "Zmiany kontraktu", 2026-12-06 "panel
 * administratora"; C# records: Identity.Core/DTO/AdminDtos.cs and
 * Notification.Core/DTO/AdminResponses.cs). Times are ISO strings in UTC.
 */

export const adminRoleSchema = z.enum(['User', 'Administrator']);
export const adminUserStatusSchema = z.enum([
  'active',
  'pending',
  'blocked',
  'deleted',
]);

const actorSchema = z.object({ id: z.string(), name: z.string() });

export const adminUserListItemSchema = z.object({
  id: z.string().check(z.minLength(1)),
  email: z.string(),
  name: z.string(),
  surname: z.string(),
  initials: z.string(),
  role: adminRoleSchema,
  status: adminUserStatusSchema,
  deniedModules: z.array(z.string()),
  createdAt: z.string(),
  lastSeenAt: z.nullable(z.string()),
  deletedAt: z.optional(z.nullable(z.string())),
  /** When a deleted account is removed for good. */
  purgeAt: z.optional(z.nullable(z.string())),
});

const adminUserCountsSchema = z.object({
  all: z.number(),
  active: z.number(),
  pending: z.number(),
  blocked: z.number(),
  deleted: z.number(),
});

export const adminUserPageSchema = z.object({
  items: z.array(adminUserListItemSchema),
  nextCursor: z.nullable(z.string()),
  total: z.number(),
  counts: adminUserCountsSchema,
});

export const adminUserSchema = z.extend(adminUserListItemSchema, {
  emailConfirmedAt: z.nullable(z.string()),
  lastSignInAt: z.nullable(z.string()),
  termsAcceptedAt: z.nullable(z.string()),
  termsVersion: z.nullable(z.string()),
  preferences: z.object({
    language: z.string(),
    emailNotifications: z.boolean(),
  }),
  block: z.nullable(
    z.object({
      blockedAt: z.string(),
      until: z.nullable(z.string()),
      reason: z.nullable(z.string()),
      showReason: z.boolean(),
      blockedBy: z.nullable(actorSchema),
    }),
  ),
});

export const auditEntrySchema = z.object({
  id: z.string(),
  action: z.string(),
  details: z.optional(z.nullable(z.record(z.string(), z.unknown()))),
  actor: z.nullable(actorSchema),
  at: z.string(),
});

export const auditPageSchema = z.object({
  items: z.array(auditEntrySchema),
  nextCursor: z.nullable(z.string()),
});

export const bulkResultSchema = z.object({
  succeeded: z.array(z.string()),
  failed: z.array(
    z.object({ id: z.string(), code: z.string(), reason: z.string() }),
  ),
});

export const sentItemSchema = z.object({
  id: z.string(),
  kind: z.enum(['update', 'announcement', 'direct']),
  title: z.string(),
  createdAt: z.string(),
  createdBy: z.nullable(actorSchema),
  audience: z.enum(['everyone', 'users']),
  recipients: z.nullable(
    z.object({
      total: z.number(),
      sent: z.number(),
      failed: z.number(),
      emailed: z.number(),
    }),
  ),
  expiresAt: z.nullable(z.string()),
  withdrawn: z.boolean(),
  status: z.enum([
    'active',
    'expired',
    'withdrawn',
    'sent',
    'partial',
    'failed',
  ]),
});

export const sentPageSchema = z.object({
  items: z.array(sentItemSchema),
  nextCursor: z.nullable(z.string()),
});

export const directBatchResultSchema = z.object({
  batchId: z.string(),
  sent: z.array(z.string()),
  failed: z.array(z.object({ recipientId: z.string(), code: z.string() })),
});
