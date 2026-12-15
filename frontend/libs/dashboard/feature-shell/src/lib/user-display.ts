import type { IdentityDto } from '@myapp/shared/util-api-contracts/identity/types';

/** Initials of the avatar: the first letter of the e-mail address, "A". */
export function initials(user: IdentityDto | null): string {
  return user ? user.email.charAt(0).toUpperCase() : '';
}
