import { ADMIN_LIMITS } from '@fr-tech/admin/data-access';
import * as z from 'zod/mini';

import type { AdminKey } from '../admin-keys';

const message = (key: AdminKey): string => key;

/** Backend `NotificationItem.LinkMaxLength`. */
const LINK_MAX = 2048;

/** `/app/...` (not `//host`) or an absolute https URL; empty = no link. */
export function isSafeLink(link: string): boolean {
  const value = link.trim();
  if (!value) return true;
  if (value.length > LINK_MAX) return false;
  if (value.startsWith('/'))
    return !value.startsWith('//') && !value.startsWith('/\\');
  try {
    return new URL(value).protocol === 'https:';
  } catch {
    return false;
  }
}

function isFutureOrEmpty(value: string): boolean {
  if (!value) return true;
  const time = new Date(value).getTime();
  return !Number.isNaN(time) && time > Date.now();
}

/** Fields of the composer; the limits are the backend's. */
export const composeSchema = z.object({
  title: z
    .string()
    .check(
      z.trim(),
      z.minLength(1, message('admin.compose.required')),
      z.maxLength(ADMIN_LIMITS.title, message('admin.compose.tooLong')),
    ),
  text: z
    .string()
    .check(
      z.trim(),
      z.minLength(1, message('admin.compose.required')),
      z.maxLength(ADMIN_LIMITS.text, message('admin.compose.tooLong')),
    ),
  /** Same rule as the backend (`NotificationLink`): an app path or https. */
  link: z
    .string()
    .check(z.refine(isSafeLink, message('admin.compose.linkInvalid'))),
  /** Local `yyyy-MM-ddTHH:mm`, empty = no end; must be in the future. */
  expires: z
    .string()
    .check(z.refine(isFutureOrEmpty, message('admin.compose.expiresPast'))),
  sendEmail: z.boolean(),
});
export type ComposeModel = z.input<typeof composeSchema>;
