import * as z from 'zod/mini';

/** NotificationDto of the Notification service (HTTP and SignalR). */
export const notificationSchema = z.object({
  id: z.string().check(z.minLength(1)),
  /** `update`: application update; `admin`: from the administrator. */
  type: z.enum(['update', 'admin']),
  audience: z.enum(['public', 'user']),
  label: z.optional(z.string()),
  title: z.string(),
  text: z.string(),
  createdAt: z.string(),
  read: z.boolean(),
  link: z.optional(z.nullable(z.string())),
});

export const notificationListSchema = z.array(notificationSchema);

/** `GET /Notification`: one page, newest first. */
export const notificationPageSchema = z.object({
  items: notificationListSchema,
  nextCursor: z.optional(z.nullable(z.string())),
});

export const unreadCountSchema = z.object({ count: z.number() });

export const deletedIdsSchema = z.object({ deletedIds: z.array(z.string()) });

/** SignalR `notificationStateChanged`: the user changed the bell on another tab or device. */
export const notificationStateChangeSchema = z.object({
  action: z.enum(['read', 'read-all', 'deleted', 'restored']),
  ids: z.array(z.string()),
  unreadCount: z.number(),
});

/** SignalR `notificationWithdrawn`: an administrator withdrew an announcement. */
export const notificationWithdrawnSchema = z.object({ id: z.string() });
