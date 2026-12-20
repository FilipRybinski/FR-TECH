import fs from 'node:fs';
import path from 'node:path';
import { PICKUP } from './env';

export interface PickedMail {
  file: string;
  to: string;
  subject: string;
  raw: string;
  /** Quoted-printable decoded text of the whole message. */
  text: string;
}

export const pickupFiles = (): string[] => fs.readdirSync(PICKUP).sort();

const decodeQuotedPrintable = (raw: string): string =>
  Buffer.from(
    raw
      .replace(/=\r?\n/g, '')
      .replace(/=([0-9A-F]{2})/gi, (_, h: string) =>
        String.fromCharCode(parseInt(h, 16)),
      ),
    'latin1',
  ).toString('utf8');

export function readMail(file: string): PickedMail {
  const raw = fs.readFileSync(path.join(PICKUP, file), 'utf8');
  const to = /^To:\s*(?:.*<)?([^>\r\n]+)>?/im.exec(raw)?.[1]?.trim() ?? '';
  const subject = /^Subject:\s*(.*)$/im.exec(raw)?.[1] ?? '';
  return { file, to, subject, raw, text: decodeQuotedPrintable(raw) };
}

/** Waits for the first new mail addressed to `to` that contains a link starting with `linkPrefix`. */
export async function waitForMail(
  before: readonly string[],
  to: string,
  linkPrefix?: string,
  timeoutMs = 25_000,
): Promise<PickedMail & { link: string | null }> {
  const known = new Set(before);
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    for (const f of pickupFiles()) {
      if (known.has(f)) continue;
      const mail = readMail(f);
      if (mail.to.toLowerCase() !== to.toLowerCase()) continue;
      const link = linkPrefix ? linkIn(mail, linkPrefix) : null;
      if (!linkPrefix || link) return { ...mail, link };
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(
    `no mail for ${to} (${linkPrefix ?? 'any'}) within ${timeoutMs} ms`,
  );
}

export function linkIn(mail: PickedMail, pathPart: string): string | null {
  const escaped = pathPart.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const m = new RegExp(`https?://localhost:8080/${escaped}[^\\s"'<>)]*`).exec(
    mail.text.replace(/&amp;/g, '&'),
  );
  return m ? m[0] : null;
}
