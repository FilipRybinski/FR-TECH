/** Paths of the admin panel, under /app/admin (HANDOFF 2026-12-06). */
export const ADMIN_PATHS: Readonly<{
  home: string;
  compose: string;
  sent: string;
  emailDeliveries: string;
  users: string;
}> = {
  home: '/app/admin',
  compose: '/app/admin/messages/new',
  sent: '/app/admin/sent',
  emailDeliveries: '/app/admin/email-deliveries',
  users: '/app/admin/users',
};
