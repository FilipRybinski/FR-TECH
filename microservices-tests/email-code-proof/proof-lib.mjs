// Shared helpers of the live proof scripts (see README.md).
import { execFileSync } from 'node:child_process';
import { randomBytes, pbkdf2Sync, randomUUID } from 'node:crypto';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
export const PICKUP = join(ROOT, 'deploy', 'local', 'mail-pickup');
export const GATEWAY = 'http://localhost:5080';
export const RUN = randomBytes(3).toString('hex');
// Random per run, never printed: Identity rules need upper, lower, digit, symbol.
export const PASSWORD = 'Aa1-' + randomBytes(18).toString('base64url');
export const UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) email-code-proof';
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export let failures = 0;
export function check(name, ok, detail = '') {
  if (!ok) failures++;
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  [' + detail + ']' : ''}`);
}

export function psql(sql) {
  return execFileSync(
    'docker',
    ['exec', '-i', 'fr-tech-local-postgres-1', 'psql', '-U', 'postgres', '-d', 'FrTechIdentity', '-tA', '-c', sql],
    { encoding: 'utf8', env: { ...process.env, MSYS_NO_PATHCONV: '1' } },
  ).trim();
}

export const browserId = () => randomBytes(32).toString('base64url');

/** One request through the Gateway; `jar` keeps cookies like a browser. */
export async function call(method, path, body, jar = {}, browser = browserId(), headers = {}) {
  const cookies = { ...jar, browser_id: browser };
  const response = await fetch(GATEWAY + path, {
    method,
    headers: {
      'User-Agent': UA,
      'Content-Type': 'application/json',
      ...headers,
      Cookie: Object.entries(cookies).map(([k, v]) => `${k}=${v}`).join('; '),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
    redirect: 'manual',
  });
  for (const line of response.headers.getSetCookie()) {
    const [pair] = line.split(';');
    const index = pair.indexOf('=');
    const name = pair.slice(0, index);
    if (/expires=thu, 01 jan 1970/i.test(line)) delete jar[name];
    else jar[name] = pair.slice(index + 1);
  }
  const text = await response.text();
  let json = null;
  try {
    json = text ? JSON.parse(text) : null;
  } catch {
    /* not JSON */
  }
  return { status: response.status, text, json, retryAfter: response.headers.get('retry-after') };
}

/** The Gateway limits per IP; wait out a 429 (up to 2 minutes) before failing. */
export async function callPatient(method, path, body, jar, browser) {
  const end = Date.now() + 120_000;
  for (;;) {
    const r = await call(method, path, body, jar, browser);
    if (r.status !== 429 || Date.now() > end) return r;
    await sleep(Math.max(2, Number(r.retryAfter) || 5) * 1000);
  }
}

/** Mails (newest last) to `email` written since `since`; `kind` filters on the decoded subject. */
export function mails(email, since, kind) {
  return readdirSync(PICKUP)
    .filter((f) => f.endsWith('.eml'))
    .map((f) => join(PICKUP, f))
    .filter((f) => statSync(f).mtimeMs >= since)
    .sort()
    .map((f) => readFileSync(f, 'utf8'))
    .filter((raw) => new RegExp(`^To:.*${email.replace(/[.+]/g, '\\$&')}`, 'mi').test(raw))
    .filter((raw) => !kind || kind.test(decodeSubject(raw)));
}

/** RFC 2047 subject: the base64 words are decoded, the plain words kept. */
export const decodeSubject = (raw) =>
  (/^Subject: (.*)$/m.exec(raw)?.[1] ?? '').replace(/=\?utf-8\?b\?([^?]*)\?=/gi, (_, b64) => Buffer.from(b64, 'base64').toString('utf8')).replace(/\s+/g, ' ');
export const CODE_MAIL = /kod logowania/i;
export const ALERT_MAIL = /Nowe logowanie/i;
export const textPart = (raw) => /Content-Type: text\/plain[^\n]*\n\n([\s\S]*?)\n--=-/.exec(raw)?.[1] ?? '';
export const codeOf = (raw) => /\b(\d{3})\s?(\d{3})\b/.exec(textPart(raw))?.slice(1, 3).join('') ?? null;

export async function waitMails(email, since, count, timeoutMs = 20_000, kind = CODE_MAIL) {
  const end = Date.now() + timeoutMs;
  for (;;) {
    const found = mails(email, since, kind);
    if (found.length >= count || Date.now() > end) return found;
    await sleep(500);
  }
}

export const emails = [];
export async function account(label, { confirmed = true } = {}) {
  const email = `proof-${label}-${RUN}@example.test`;
  emails.push(email);
  const r = await callPatient('POST', '/Identity/SignUp', { email, password: PASSWORD, acceptTerms: true, language: 'pl' });
  if (r.status === 503 && r.text.includes('SIGN_UP_UNAVAILABLE')) {
    // Registration is switched off on purpose: build the synthetic fixture in the local database, flags untouched.
    const salt = randomBytes(16);
    const sub = pbkdf2Sync(PASSWORD, salt, 100000, 32, 'sha512');
    const h = Buffer.alloc(13); h[0] = 1; h.writeUInt32BE(2, 1); h.writeUInt32BE(100000, 5); h.writeUInt32BE(16, 9);
    const hash = Buffer.concat([h, salt, sub]).toString('base64');
    const id = randomUUID();
    psql(`insert into "Identities" ("Id","Email","Password","RoleId","CreatedAt","HasPassword","AccessStamp","ShowBlockReason") select '${id}','${email}','${hash}',"RoleId",now() at time zone 'utc',true,gen_random_uuid(),false from "Identities" limit 1`);
    psql(`insert into "UserPreferences" ("UserId","Theme","Language","EmailNotifications","UpdatedAt","TextScale") select '${id}',"Theme","Language","EmailNotifications",now() at time zone 'utc',"TextScale" from "UserPreferences" limit 1`);
  } else if (![200, 201, 204].includes(r.status)) throw new Error(`sign-up ${label}: ${r.status} ${r.text.slice(0, 200)}`);
  if (confirmed) psql(`update "Identities" set "EmailConfirmedAt"=now() at time zone 'utc' where "Email"='${email}'`);
  return email;
}

export const userId = (email) => psql(`select "Id" from "Identities" where "Email"='${email}'`);
export const row = (id) => psql(`select "Attempts"||'|'||"IssuedCount"||'|'||coalesce("ConsumedAt"::text,'-') from "SignInCodes" where "UserId"='${id}'`);
export const request = (email, jar) => callPatient('POST', '/Identity/SignIn/Code/Request', { email }, jar);
export const verify = (email, code, jar, browser) =>
  callPatient('POST', '/Identity/SignIn/Code', { email, code, rememberMe: false }, jar, browser);
/** Moves the last request into the past so the 60 s cooldown does not make the proof slow. */
export const age = (id, seconds) =>
  psql(`update "SignInCodes" set "CreatedAt"="CreatedAt" - interval '${seconds} seconds' where "UserId"='${id}'`);

export async function issue(email, id) {
  const known = mails(email, startedAt, CODE_MAIL).length;
  const r = await request(email);
  const found = await waitMails(email, startedAt, known + 1);
  const mail = found.length > known ? found[found.length - 1] : undefined;
  return { r, mail, code: mail ? codeOf(mail) : null };
}

process.on('exit', () => {
  try {
    const list = emails.map((e) => `'${e}'`).join(',');
    if (list) psql(`delete from "Identities" where "Email" in (${list})`);
    console.log('left after cleanup: Identities', psql('select count(*) from "Identities"'));
  } catch (error) {
    console.log('cleanup failed:', error.message);
  }
});


export const startedAt = Date.now() - 1000;
