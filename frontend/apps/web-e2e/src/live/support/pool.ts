import fs from 'node:fs';
import path from 'node:path';
import { type Account, enableTwoFactor, registerAccount } from './accounts';
import { EVIDENCE } from './env';

/**
 * Registration is capped per client address and day, so the synthetic accounts are created once and kept in a
 * JSON file next to the evidence; later runs reuse them. A password that a flow changes is written back here.
 */
export type PoolKey =
  | 'plain'
  | 'twofa'
  | 'googleOne'
  | 'googleTwo'
  | 'disTrusted'
  | 'disUnknown'
  | 'disCancel'
  | 'disDelay'
  | 'reauthNoCodes'
  | 'disSessions'
  | 'disChainT'
  | 'disChainU';

const file = path.join(EVIDENCE, 'accounts.json');

export const readPool = (): Partial<Record<PoolKey, Account>> =>
  fs.existsSync(file) ? JSON.parse(fs.readFileSync(file, 'utf8')) : {};

export function savePool(pool: Partial<Record<PoolKey, Account>>): void {
  fs.mkdirSync(EVIDENCE, { recursive: true });
  fs.writeFileSync(file, JSON.stringify(pool, null, 1));
}

export async function poolAccount(
  key: PoolKey,
  create: () => Promise<Account>,
): Promise<Account> {
  const pool = readPool();
  const existing = pool[key];
  if (existing) return existing;
  const account = await create();
  savePool({ ...readPool(), [key]: account });
  return account;
}

export const poolPlain = (key: PoolKey, tag: string, email?: string) =>
  poolAccount(key, () => registerAccount(tag, 'pl', email));
export const poolTwoFactor = (key: PoolKey, tag: string, email?: string) =>
  poolAccount(key, async () =>
    enableTwoFactor(await registerAccount(tag, 'pl', email)),
  );

export function updatePassword(key: PoolKey, password: string): void {
  const pool = readPool();
  const a = pool[key];
  if (a) savePool({ ...pool, [key]: { ...a, password } });
}
