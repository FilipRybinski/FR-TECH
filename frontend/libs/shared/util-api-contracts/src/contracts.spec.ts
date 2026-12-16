import type { AccountDto } from './generated/identity/types.gen';
import { zAccountDto, zSessionDto } from './generated/identity/zod.gen';

// Shape the backend writes (UtcDateTimeConverter: `Z` times; nulls are written).
const account: AccountDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'anna@example.com',
  createdAt: '2026-11-12T10:00:00Z',
  emailConfirmedAt: null,
  hasPassword: true,
  pendingEmail: null,
  twoFactorEnabled: false,
  twoFactorDisable: { pending: null },
  recoveryCodesLeft: 0,
  google: { linked: false, email: null },
};

const without = (...keys: string[]) =>
  Object.fromEntries(
    Object.entries(account).filter(([key]) => !keys.includes(key)),
  );

describe('generated API contracts', () => {
  it('accept a response as the backend writes it', () => {
    expect(zAccountDto.parse(account)).toEqual(account);
  });

  it('require C# nullable members of a response, as null', () => {
    expect(zAccountDto.safeParse(without('pendingEmail')).success).toBe(false);
  });

  it('require non-nullable members', () => {
    expect(zAccountDto.safeParse(without('email')).success).toBe(false);
  });

  it('accept times with an offset', () => {
    const session = {
      id: '7d1f6c1e-0000-4000-8000-0000000000c1',
      current: true,
      browser: 'Chrome',
      os: 'Windows',
      device: 'desktop',
      method: 'password',
      ipMasked: null,
      createdAt: '2026-11-12T10:00:00+01:00',
      lastSeenAt: '2026-11-12T10:00:00Z',
    };
    expect(zSessionDto.safeParse(session).success).toBe(true);
  });
});
