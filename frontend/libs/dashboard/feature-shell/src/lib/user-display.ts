import type { IdentityDto } from '@myapp/shared/util-api-contracts/identity/types';

/** "Ala Kowalska" */
export function fullName(user: IdentityDto | null): string {
  return user ? `${user.name} ${user.surname}`.trim() : '';
}

/** "AK" */
export function initials(user: IdentityDto | null): string {
  return user
    ? `${user.name.charAt(0)}${user.surname.charAt(0)}`.toUpperCase()
    : '';
}
