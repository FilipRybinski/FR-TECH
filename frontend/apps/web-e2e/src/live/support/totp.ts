import { createHmac } from 'node:crypto';

const ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';

/** RFC 6238 code (SHA-1, 6 digits, 30 s) from a Base32 secret. `stepOffset` moves to a neighbouring window. */
export function totp(secret: string, stepOffset = 0): string {
  const bits = [...secret.replace(/=+$/, '').toUpperCase()]
    .map((c) => ALPHABET.indexOf(c).toString(2).padStart(5, '0'))
    .join('');
  const key = Buffer.from(
    (bits.match(/.{8}/g) ?? []).map((b) => parseInt(b, 2)),
  );
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(
    BigInt(Math.floor(Date.now() / 30_000) + stepOffset),
  );
  const h = createHmac('sha1', key).update(counter).digest();
  const offset = (h[h.length - 1] ?? 0) & 15;
  return String((h.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).padStart(
    6,
    '0',
  );
}

const lastStep = new Map<string, number>();

/** A code for a window this secret has not used yet (the server refuses a replayed window): waits for the next one when needed. */
export async function freshCode(secret: string): Promise<string> {
  const step = () => Math.floor(Date.now() / 30_000);
  const last = lastStep.get(secret) ?? -1;
  if (step() <= last) {
    await new Promise((r) =>
      setTimeout(r, (last + 1) * 30_000 - Date.now() + 500),
    );
  }
  lastStep.set(secret, step());
  return totp(secret);
}
