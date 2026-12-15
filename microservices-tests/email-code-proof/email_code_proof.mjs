#!/usr/bin/env node
/**
 * Repeatable proof of "sign in with a code from e-mail" (docs/ARCHITECTURE.md
 * D-U11). It talks to the LOCAL stack through the Gateway
 * (http://localhost:5080), reads the mails the Mailer drops in
 * `deploy/local/mail-pickup/` and checks the Identity database through
 * `docker exec`.
 *
 * What it proves (each line prints PASS/FAIL with the evidence):
 *   * a known and an unknown address get the identical answer (204, no body);
 *   * only a known, confirmed, active account gets a mail (unknown, unconfirmed,
 *     blocked: none); the mail has the code, the impersonal copy, no name;
 *   * the database keeps only a 32-byte hash, a 10 minute expiry, and no code;
 *   * a wrong code is 400 INVALID_SIGN_IN_CODE and is counted; the right code
 *     signs in once (session method "email-code", cookies set, IsAuthorized
 *     works, the new-session alert mail goes out) and cannot be used again;
 *   * a new request invalidates the previous code; a request inside the 60 s
 *     cooldown sends no second mail but answers the same;
 *   * 5 wrong codes lock the code (the right one is refused afterwards);
 *   * an expired code, and a code of an account blocked after the mail, fail;
 *   * the code never appears in the Identity or Mailer container logs;
 *   * the Gateway limits requests per IP (429 + Retry-After).
 *
 * It creates throw-away accounts and removes them at the end. No secrets are
 * stored: the password is random per run and only exists in memory.
 * Run: node microservices-tests/email-code-proof/email_code_proof.mjs | tee result.txt
 * Needs: the local stack (deploy/local), Node 20+, docker.
 */
import { execFileSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const PICKUP = join(ROOT, 'deploy', 'local', 'mail-pickup');
const GATEWAY = 'http://localhost:5080';
const RUN = randomBytes(3).toString('hex');
// Random per run, never printed: Identity rules need upper, lower, digit, symbol.
const PASSWORD = 'Aa1-' + randomBytes(18).toString('base64url');
const UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) email-code-proof';
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

let failures = 0;
function check(name, ok, detail = '') {
  if (!ok) failures++;
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  [' + detail + ']' : ''}`);
}

function psql(sql) {
  return execFileSync(
    'docker',
    ['exec', '-i', 'fr-tech-local-postgres-1', 'psql', '-U', 'postgres', '-d', 'FrTechIdentity', '-tA', '-c', sql],
    { encoding: 'utf8', env: { ...process.env, MSYS_NO_PATHCONV: '1' } },
  ).trim();
}

const browserId = () => randomBytes(32).toString('base64url');

/** One request through the Gateway; `jar` keeps cookies like a browser. */
async function call(method, path, body, jar = {}, browser = browserId()) {
  const cookies = { ...jar, browser_id: browser };
  const response = await fetch(GATEWAY + path, {
    method,
    headers: {
      'User-Agent': UA,
      'Content-Type': 'application/json',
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
async function callPatient(method, path, body, jar, browser) {
  const end = Date.now() + 120_000;
  for (;;) {
    const r = await call(method, path, body, jar, browser);
    if (r.status !== 429 || Date.now() > end) return r;
    await sleep(Math.max(2, Number(r.retryAfter) || 5) * 1000);
  }
}

/** Mails (newest last) to `email` written since `since`; `kind` filters on the decoded subject. */
function mails(email, since, kind) {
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
const decodeSubject = (raw) =>
  (/^Subject: (.*)$/m.exec(raw)?.[1] ?? '').replace(/=\?utf-8\?b\?([^?]*)\?=/gi, (_, b64) => Buffer.from(b64, 'base64').toString('utf8')).replace(/\s+/g, ' ');
const CODE_MAIL = /kod logowania/i;
const ALERT_MAIL = /Nowe logowanie/i;
const textPart = (raw) => /Content-Type: text\/plain[^\n]*\n\n([\s\S]*?)\n--=-/.exec(raw)?.[1] ?? '';
const codeOf = (raw) => /\b(\d{3})\s?(\d{3})\b/.exec(textPart(raw))?.slice(1, 3).join('') ?? null;

async function waitMails(email, since, count, timeoutMs = 20_000, kind = CODE_MAIL) {
  const end = Date.now() + timeoutMs;
  for (;;) {
    const found = mails(email, since, kind);
    if (found.length >= count || Date.now() > end) return found;
    await sleep(500);
  }
}

const emails = [];
async function account(label, { confirmed = true } = {}) {
  const email = `proof-${label}-${RUN}@example.test`;
  emails.push(email);
  const r = await callPatient('POST', '/Identity/SignUp', { email, password: PASSWORD, acceptTerms: true, language: 'pl' });
  if (![200, 201, 204].includes(r.status)) throw new Error(`sign-up ${label}: ${r.status} ${r.text.slice(0, 200)}`);
  if (confirmed) psql(`update "Identities" set "EmailConfirmedAt"=now() at time zone 'utc' where "Email"='${email}'`);
  return email;
}

const userId = (email) => psql(`select "Id" from "Identities" where "Email"='${email}'`);
const row = (id) => psql(`select "Attempts"||'|'||"IssuedCount"||'|'||coalesce("ConsumedAt"::text,'-') from "SignInCodes" where "UserId"='${id}'`);
const request = (email, jar) => callPatient('POST', '/Identity/SignIn/Code/Request', { email }, jar);
const verify = (email, code, jar, browser) =>
  callPatient('POST', '/Identity/SignIn/Code', { email, code, rememberMe: false }, jar, browser);
/** Moves the last request into the past so the 60 s cooldown does not make the proof slow. */
const age = (id, seconds) =>
  psql(`update "SignInCodes" set "CreatedAt"="CreatedAt" - interval '${seconds} seconds' where "UserId"='${id}'`);

async function issue(email, id) {
  const since = Date.now() - 300;
  const r = await request(email);
  const [mail] = await waitMails(email, since, 1);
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

console.log('== run', RUN, new Date().toISOString());
console.log('images:', execFileSync('docker', ['ps', '--format', '{{.Names}} {{.Image}}'], { encoding: 'utf8' })
  .split('\n').filter((l) => /identity|mailer|gateway/.test(l)).join(' | '));
console.log('migration:', psql(`select "MigrationId" from "__EFMigrationsHistory" order by 1 desc limit 1`));
console.log('session method constraint:', psql(`select pg_get_constraintdef(oid) from pg_constraint where conname='CK_UserSessions_Method'`));

const startedAt = Date.now() - 1000;
const A = await account('a');
const idA = userId(A);

// 1. identical answer for known and unknown addresses; no mail for unknown
const unknown = `proof-nobody-${RUN}@example.test`;
const known = await request(A);
const none = await request(unknown);
check('known and unknown address: same status and empty body', known.status === 204 && none.status === 204 && known.text === '' && none.text === '', `${known.status}/${none.status}`);
const [mailA] = await waitMails(A, startedAt, 1);
await sleep(1500);
check('mail goes to the known account only', !!mailA && mails(unknown, startedAt, CODE_MAIL).length === 0);
const code1 = mailA ? codeOf(mailA) : null;
check('mail carries a 6-digit code', !!code1 && /^\d{6}$/.test(code1));
const body = mailA ? textPart(mailA) : '';
check('mail is impersonal (greeting without a name) and mentions 10 minutes', /^Cześć,/m.test(body) && /10 minut/.test(body), decodeSubject(mailA ?? ''));

// 2. what the database holds
check('database keeps a 32-byte hash and a 10 minute expiry, not the code',
  psql(`select length("CodeHash")||'|'||extract(epoch from ("ExpiresAt"-"CreatedAt"))::int from "SignInCodes" where "UserId"='${idA}'`) === '32|600'
  && !psql(`select encode("CodeHash",'hex')||"KeyProtected" from "SignInCodes" where "UserId"='${idA}'`).includes(code1 ?? '#'));

// 3. cooldown: second request inside 60 s answers the same, sends nothing
const before = mails(A, startedAt, CODE_MAIL).length;
const again = await request(A);
await sleep(1500);
check('request inside the cooldown: same answer, no second mail', again.status === 204 && mails(A, startedAt, CODE_MAIL).length === before);

// 4. wrong code counted, right code signs in once
const jarA = {};
const browserA = browserId();
const wrong = await verify(A, code1 === '000000' ? '111111' : '000000', jarA, browserA);
check('wrong code: 400 INVALID_SIGN_IN_CODE', wrong.status === 400 && wrong.json?.code === 'INVALID_SIGN_IN_CODE', `${wrong.status} ${wrong.json?.code}`);
check('wrong code is counted', row(idA).startsWith('1|'), row(idA));
const ok = await verify(A, code1, jarA, browserA);
check('right code signs in (200, no name in the body)', ok.status === 200 && ok.json?.email === A && !('name' in (ok.json ?? {})) && !('surname' in (ok.json ?? {})), `${ok.status}`);
check('session cookies are set', Object.keys(jarA).length >= 2, Object.keys(jarA).filter((k) => k !== 'browser_id').join(','));
check('session method is "email-code"', psql(`select "Method" from "UserSessions" where "UserId"='${idA}' order by "CreatedAt" desc limit 1`) === 'email-code');
const me = await call('GET', '/Identity/IsAuthorized', undefined, jarA, browserA);
check('IsAuthorized accepts the new session', me.status === 200 && me.json?.email === A);
check('the very first sign-in of an account sends no new-browser alert', mails(A, startedAt, ALERT_MAIL).length === 0);
const reuse = await verify(A, code1, {}, browserId());
check('the same code cannot be used twice', reuse.status === 400 && reuse.json?.code === 'INVALID_SIGN_IN_CODE', `${reuse.status}`);

// 5. a new request invalidates the previous code
age(idA, 120);
const first = await issue(A, idA);
age(idA, 120);
const second = await issue(A, idA);
check('two codes were mailed', !!first.code && !!second.code && first.code !== second.code);
const oldOne = await verify(A, first.code, {}, browserId());
check('the previous code no longer works', oldOne.status === 400, `${oldOne.status}`);
const newOne = await verify(A, second.code, {}, browserId());
check('the newest code works', newOne.status === 200, `${newOne.status}`);
const alert = await waitMails(A, startedAt, 1, 15_000, ALERT_MAIL);
check('a sign-in from a new browser sends the new-session alert mail', alert.length === 1, alert.map(decodeSubject).join(' / '));

// 6. attempt limit
age(idA, 120);
const limit = await issue(A, idA);
let statuses = [];
for (let i = 0; i < 5; i++) statuses.push((await verify(A, '000000' === limit.code ? '111111' : '000000', {}, browserId())).status);
const afterLimit = await verify(A, limit.code, {}, browserId());
check('5 wrong codes lock the code: the right one is refused', statuses.every((s) => s === 400 || s === 429) && afterLimit.status !== 200, `${statuses.join(',')} then ${afterLimit.status}; row ${row(idA)}`);

// 7. expired code
const B = await account('b');
const idB = userId(B);
const exp = await issue(B, idB);
psql(`update "SignInCodes" set "ExpiresAt"=now() at time zone 'utc' - interval '1 minute' where "UserId"='${idB}'`);
const expired = await verify(B, exp.code, {}, browserId());
check('expired code is refused', expired.status === 400, `${expired.status}`);

// 8. blocked after the mail, unconfirmed, blocked before the request
const C = await account('c');
const idC = userId(C);
const blockedLater = await issue(C, idC);
psql(`update "Identities" set "BlockedAt"=now() at time zone 'utc', "BlockReason"='proof' where "Id"='${idC}'`);
const jarC = {};
const blockedTry = await verify(C, blockedLater.code, jarC, browserId());
check('account blocked after the mail: right code is refused, no session', blockedTry.status !== 200 && !Object.keys(jarC).some((k) => k !== 'browser_id'), `${blockedTry.status} ${blockedTry.json?.code ?? ''}`);
const sinceBlocked = Date.now() - 500;
age(idC, 120);
const blockedReq = await request(C);
await sleep(2000);
check('blocked account: same answer, no mail', blockedReq.status === 204 && mails(C, sinceBlocked, CODE_MAIL).length === 0);
const D = await account('d', { confirmed: false });
const sinceD = Date.now() - 500;
const unconfirmedReq = await request(D);
await sleep(2000);
check('unconfirmed account: same answer, no mail', unconfirmedReq.status === 204 && mails(D, sinceD, CODE_MAIL).length === 0);

// 9. the code is not in the logs
const secrets = [code1, first.code, second.code, limit.code, exp.code].filter(Boolean);
let leaked = [];
for (const container of ['fr-tech-local-identity-1', 'fr-tech-local-mailer-1', 'fr-tech-local-gateway-1']) {
  const logs = execFileSync('docker', ['logs', '--since', '1h', container], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 1 << 28 });
  const bad = secrets.filter((c) => new RegExp(`(?<![0-9a-f])${c}(?![0-9a-f])`).test(logs));
  if (bad.length) leaked.push(`${container}:${bad.length}`);
}
check('no code appears in the Identity, Mailer or Gateway logs (last hour)', leaked.length === 0, leaked.join(' '));

// 10. Gateway limit per IP (last: it makes this IP wait for a minute)
let limited = null;
for (let i = 0; i < 12 && !limited; i++) {
  const r = await call('POST', '/Identity/SignIn/Code/Request', { email: `proof-flood-${RUN}-${i}@example.test` });
  if (r.status === 429) limited = r;
}
check('Gateway answers 429 with Retry-After on a flood of requests', !!limited && !!limited.retryAfter, `${limited?.status} Retry-After=${limited?.retryAfter}`);

console.log(failures === 0 ? '\nALL CHECKS PASSED' : `\n${failures} CHECK(S) FAILED`);
process.exitCode = failures === 0 ? 0 : 1;
