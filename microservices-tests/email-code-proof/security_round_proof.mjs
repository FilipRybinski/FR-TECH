#!/usr/bin/env node
/**
 * Live proof of the security round on the sign-in code (docs/ARCHITECTURE.md D-U11), against the LOCAL stack
 * (deploy/local). Complements email_code_proof.mjs. Each line prints PASS/FAIL with its evidence.
 *
 *   S1  a code is bound to the account state: a changed access stamp kills a mailed code, a new request works again;
 *   S2  mail queued while the account changes (address, block): the Mailer sends nothing (Docker `pause` of the Mailer
 *       holds the queued message back deterministically);
 *   S3  no code in the message transport: a spy queue copies every message published to the message exchanges
 *       (request, account notice, fault, error), and the Identity / Mailer databases are scanned after the run;
 *   S4  parallel use of one code: five simultaneous requests, exactly one session;
 *   S5  two-step verification: the code step ends in TWO_FACTOR_REQUIRED, no session cookie and no session row before
 *       the second step; a wrong second step does not sign in; the right one does;
 *   S6  response time: known and unknown addresses (code request, forgot password, resend confirmation) measured inside
 *       the compose network, Mann-Whitney test + medians;
 *   S7  forwarded headers: extra X-Forwarded-For entries do not change the bucket of the Gateway limit.
 *
 * Throw-away accounts only; the password is random per run and kept in memory. Run:
 *   node microservices-tests/email-code-proof/security_round_proof.mjs | tee result.txt
 * Needs: the local stack, Node 20+, docker (the image node:22-alpine for S6).
 */
import { execFileSync } from 'node:child_process';
import { createHmac } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  CODE_MAIL, PASSWORD, RUN, account, age, browserId, call, callPatient, check, codeOf, emails, failures, issue, mails, psql,
  request, sleep, startedAt, userId, verify, waitMails,
} from './proof-lib.mjs';

const HERE = dirname(fileURLToPath(import.meta.url));
const MAILER = 'fr-tech-local-mailer-1';
const SPY = `proof-spy-${RUN}`;
const EXCHANGES = [
  'Identity.Application.Messages:SendSignInCode',
  'Identity.Application.Messages:SendAccountEmail',
  'Mailer.Contracts:AccountNoticeEmail',
  'AccountNoticeEmail_error',
  'MassTransit:Fault--Mailer.Contracts:AccountNoticeEmail--',
];
const env = { ...process.env, MSYS_NO_PATHCONV: '1' };
const docker = (...args) => execFileSync('docker', args, { encoding: 'utf8', env, maxBuffer: 1 << 29, stdio: ['ignore', 'pipe', 'pipe'] });
const rabbit = (...args) => docker('exec', 'fr-tech-local-rabbitmq-1', 'rabbitmqadmin', ...args);
const esc = (s) => s.replace(/[.+*?^${}()|[\]\\]/g, '\\$&');
const hasCode = (text, code) => new RegExp(`(?<![0-9a-f])${code}(?![0-9a-f])`).test(text);

let mailerPaused = false;
const pauseMailer = () => { docker('pause', MAILER); mailerPaused = true; };
const resumeMailer = () => { if (mailerPaused) { docker('unpause', MAILER); mailerPaused = false; } };
process.on('exit', () => {
  try { resumeMailer(); } catch { /* already running */ }
  try { rabbit('delete', 'queue', '--name', SPY); } catch { /* not created */ }
});

function base32(secret) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const char of secret.replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(char).toString(2).padStart(5, '0');
  const bytes = [];
  for (let i = 0; i + 8 <= bits.length; i += 8) bytes.push(parseInt(bits.slice(i, i + 8), 2));
  return Buffer.from(bytes);
}
function totp(secret, offsetSteps = 0) {
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000) + offsetSteps));
  const hmac = createHmac('sha1', base32(secret)).update(counter).digest();
  const offset = hmac[19] & 15;
  const value = (hmac.readUInt32BE(offset) & 0x7fffffff) % 1_000_000;
  return String(value).padStart(6, '0');
}

console.log('== security round proof', RUN, new Date().toISOString());
console.log('images:', docker('ps', '--format', '{{.Names}} {{.Image}}').split('\n').filter((l) => /identity|mailer|gateway/.test(l)).join(' | '));
console.log('migration:', psql(`select "MigrationId" from "__EFMigrationsHistory" order by 1 desc limit 1`));

// spy queue: a copy of everything on the message exchanges of the sign-in code path
rabbit('declare', 'queue', '--name', SPY, '--durable', 'true');
for (const source of EXCHANGES) {
  rabbit('declare', 'binding', '--source', source, '--destination-type', 'queue', '--destination', SPY, '--routing-key', '#');
}

// ---------- S1: the code is bound to the account state ----------
const E = await account('stamp');
const idE = userId(E);
const e1 = await issue(E, idE);
check('S1 mailed code has 6 digits', /^\d{6}$/.test(e1.code ?? ''));
const stampBefore = psql(`select "AccessStamp" from "Identities" where "Id"='${idE}'`);
const stampBound = psql(`select "AccessStamp" from "SignInCodes" where "UserId"='${idE}'`);
check('S1 the code row carries the access stamp of the account', stampBefore === stampBound && stampBefore.length === 36, stampBound);
psql(`update "Identities" set "AccessStamp"=gen_random_uuid() where "Id"='${idE}'`); // what a password / role / block change does
const jarE = {};
const stale = await verify(E, e1.code, jarE, browserId());
check('S1 after the account changed, the mailed code is refused (400 INVALID_SIGN_IN_CODE), no session',
  stale.status === 400 && stale.json?.code === 'INVALID_SIGN_IN_CODE' && !Object.keys(jarE).some((k) => k !== 'browser_id'), `${stale.status} ${stale.json?.code}`);
age(idE, 120);
const e2 = await issue(E, idE);
const fresh = await verify(E, e2.code, {}, browserId());
check('S1 a new request after the change gives a working code', fresh.status === 200, `${fresh.status}`);

// ---------- S2 + S3: mail queued while the account changes ----------
const F = await account('moved');
const G = await account('blocked');
const H = await account('plain');
const [idF, idG, idH] = [F, G, H].map(userId);
const sinceQueue = Date.now() - 500;
pauseMailer();
for (const address of [F, G, H]) await request(address);
await sleep(6000); // Identity: request -> consumer -> AccountNoticeEmail waits for the paused Mailer
const movedTo = `proof-moved-new-${RUN}@example.test`;
emails.push(movedTo); // removed on exit like the other accounts
psql(`update "Identities" set "Email"='${movedTo}', "AccessStamp"=gen_random_uuid() where "Id"='${idF}'`);
psql(`update "Identities" set "BlockedAt"=now() at time zone 'utc', "BlockReason"='proof', "AccessStamp"=gen_random_uuid() where "Id"='${idG}'`);
resumeMailer();
await waitMails(H, sinceQueue, 1, 30_000);
await sleep(4000);
check('S2 address changed while the mail was queued: nothing sent to the old or the new address',
  mails(F, sinceQueue, CODE_MAIL).length === 0 && mails(movedTo, sinceQueue, CODE_MAIL).length === 0);
check('S2 account blocked while the mail was queued: nothing sent', mails(G, sinceQueue, CODE_MAIL).length === 0);
check('S2 unchanged account still gets its mail after the Mailer resumed', mails(H, sinceQueue, CODE_MAIL).length === 1);
check('S2 no code row was created for the two changed accounts',
  psql(`select count(*) from "SignInCodes" where "UserId" in ('${idF}','${idG}')`) === '0');
const codeH = codeOf(mails(H, sinceQueue, CODE_MAIL)[0] ?? '');

// ---------- S3: nothing with a code in the transport or the databases ----------
const spyText = rabbit('get', 'messages', '-q', SPY, '-c', '500', '-a', 'ack_requeue_true', '--table-style', 'borderless');
const allCodes = [e1.code, e2.code, codeH].filter(Boolean);
check('S3 spy queue saw the request and the account-notice messages', /SendSignInCode|AccountNoticeEmail/.test(spyText) && spyText.length > 500, `${spyText.length} chars`);
check('S3 no mailed code appears in any message copied from the exchanges', !allCodes.some((c) => hasCode(spyText, c)));
check('S3 the account-notice message has no code field at all', !/"(signInCode|code)"\s*:/i.test(spyText));
const dumpIdentity = docker('exec', 'fr-tech-local-postgres-1', 'pg_dump', '-U', 'postgres', '-d', 'FrTechIdentity', '--data-only');
const dumpMailer = docker('exec', 'fr-tech-local-postgres-1', 'pg_dump', '-U', 'postgres', '-d', 'FrTechMailer', '--data-only');
check('S3 no mailed code in the Identity database (outbox, inbox, code table: hash only)', !allCodes.some((c) => hasCode(dumpIdentity, c)), `${dumpIdentity.length} chars scanned`);
check('S3 no mailed code in the Mailer database', !allCodes.some((c) => hasCode(dumpMailer, c)), `${dumpMailer.length} chars scanned`);
const errorQueues = ['AccountNoticeEmail_error', 'ConfirmationEmail_error'];
const errText = errorQueues.map((q) => rabbit('get', 'messages', '-q', q, '-c', '100', '-a', 'ack_requeue_true', '--table-style', 'borderless')).join('\n');
check('S3 messages waiting in the error queues carry no code field', !/"(signInCode|code)"\s*:/i.test(errText));

// ---------- S5 (before the slow parts): two-step verification ----------
const T = await account('twofactor');
const idT = userId(T);
const jarT = {};
const browserT = browserId();
const signedIn = await callPatient('POST', '/Identity/SignIn', { email: T, password: PASSWORD, rememberMe: false }, jarT, browserT);
const setup = await callPatient('POST', '/Identity/TwoFactor/Setup', { password: PASSWORD }, jarT, browserT);
let secret = setup.json?.secret;
await sleep(100);
const enable = secret ? await callPatient('POST', '/Identity/TwoFactor/Enable', { code: totp(secret) }, jarT, browserT) : { status: 0 };
check('S5 two-step verification enabled on the throw-away account', signedIn.status === 200 && enable.status === 200, `${signedIn.status}/${setup.status}/${enable.status}`);
age(idT, 120);
const sessionsBefore = psql(`select count(*) from "UserSessions" where "UserId"='${idT}'`);
const t1 = await issue(T, idT);
const jarStep1 = {};
const browserStep1 = browserId();
const step1 = await verify(T, t1.code, jarStep1, browserStep1);
check('S5 right e-mail code on an account with 2FA: TWO_FACTOR_REQUIRED + challenge, not a session',
  step1.status === 200 && step1.json?.code === 'TWO_FACTOR_REQUIRED' && !!step1.json?.challenge, `${step1.status} ${step1.json?.code}`);
check('S5 no session cookie and no session row before step 2',
  !Object.keys(jarStep1).some((k) => k !== 'browser_id') && psql(`select count(*) from "UserSessions" where "UserId"='${idT}'`) === sessionsBefore);
const isAuth = await call('GET', '/Identity/IsAuthorized', undefined, jarStep1, browserStep1);
// IsAuthorized answers 204 (no identity) for an anonymous browser; a signed-in one gets 200 with the account.
check('S5 IsAuthorized knows no account for the half-signed browser', isAuth.status === 204 && !isAuth.text, `${isAuth.status} ${isAuth.text.slice(0, 40)}`);
const wrong2 = await callPatient('POST', '/Identity/SignIn/TwoFactor', { challenge: step1.json.challenge, code: '000000' === totp(secret) ? '111111' : '000000' }, jarStep1, browserStep1);
check('S5 a wrong second step does not sign in', wrong2.status === 400 && !Object.keys(jarStep1).some((k) => k !== 'browser_id'), `${wrong2.status} ${wrong2.json?.code}`);
// the TOTP step used for "Enable" is used up; take the next 30 s step (accepted by the +/- 1 step window)
const right2 = await callPatient('POST', '/Identity/SignIn/TwoFactor', { challenge: step1.json.challenge, code: totp(secret, 1) }, jarStep1, browserStep1);
check('S5 the right second step signs in (cookies set, session method email-code)',
  right2.status === 200 && Object.keys(jarStep1).includes('token') && psql(`select "Method" from "UserSessions" where "UserId"='${idT}' order by "CreatedAt" desc limit 1`) === 'email-code',
  `${right2.status} ${right2.json?.code ?? ''}`);
const stampT = psql(`select "AccessStamp" from "Identities" where "Id"='${idT}'`);
age(idT, 120);
const t2 = await issue(T, idT);
const step1b = await verify(T, t2.code, {}, browserId());
psql(`update "Identities" set "AccessStamp"=gen_random_uuid() where "Id"='${idT}'`);
const lateStep2 = await callPatient('POST', '/Identity/SignIn/TwoFactor', { challenge: step1b.json?.challenge ?? 'x', code: totp(secret, 1) }, {}, browserId());
check('S5 a challenge issued before an account change is refused at step 2', step1b.json?.code === 'TWO_FACTOR_REQUIRED' && lateStep2.status === 400, `${lateStep2.status} ${lateStep2.json?.code}`);
void stampT;

// ---------- S6: response times, known vs unknown ----------
const KC = await account('known-confirmed');
const KU = await account('known-unconfirmed', { confirmed: false });
const probe = readFileSync(join(HERE, 'timing_probe.mjs'), 'utf8');
const timingRaw = execFileSync('docker', ['run', '--rm', '-i', '--network', 'fr-tech-local_default',
  '-e', 'TARGET=http://identity:8080', '-e', `KNOWN_CONFIRMED=${KC}`, '-e', `KNOWN_UNCONFIRMED=${KU}`, '-e', 'SAMPLES=150',
  'node:22-alpine', 'node', '--input-type=module', '-'], { input: probe, encoding: 'utf8', env, maxBuffer: 1 << 28, stdio: ['pipe', 'pipe', 'pipe'] });
const timing = JSON.parse(timingRaw.trim().split('\n').pop());
const median = (a) => [...a].sort((x, y) => x - y)[Math.floor(a.length / 2)];
function rankSumZ(a, b) {
  const all = [...a.map((v) => [v, 0]), ...b.map((v) => [v, 1])].sort((x, y) => x[0] - y[0]);
  const ranks = new Array(all.length);
  for (let i = 0; i < all.length;) {
    let j = i;
    while (j + 1 < all.length && all[j + 1][0] === all[i][0]) j++;
    for (let k = i; k <= j; k++) ranks[k] = (i + j) / 2 + 1;
    i = j + 1;
  }
  const r1 = all.reduce((sum, item, i) => sum + (item[1] === 0 ? ranks[i] : 0), 0);
  const n1 = a.length;
  const n2 = b.length;
  const u = r1 - (n1 * (n1 + 1)) / 2;
  const mean = (n1 * n2) / 2;
  const sd = Math.sqrt((n1 * n2 * (n1 + n2 + 1)) / 12);
  return (u - mean) / sd;
}
for (const [name, { knownMs, unknownMs, statuses }] of Object.entries(timing)) {
  const mk = median(knownMs);
  const mu = median(unknownMs);
  const z = rankSumZ(knownMs, unknownMs);
  const diff = Math.abs(mk - mu);
  check(`S6 ${name}: same status for known and unknown (${statuses.join(',')}), medians ${mk.toFixed(2)} vs ${mu.toFixed(2)} ms, |z|=${Math.abs(z).toFixed(2)}`,
    statuses.length === 1 && statuses[0] === 204 && (Math.abs(z) < 3 || diff < 0.5), `n=${knownMs.length}+${unknownMs.length}, diff ${diff.toFixed(2)} ms`);
}

// ---------- S4 + S7 last: they need a quiet Gateway window (5 per minute per IP) ----------
// The timing section queued hundreds of messages; they retry with back-off when Postgres reports a serialization
// conflict (MassTransit outbox, repeatable read). Wait until the queues are quiet so the code mail is not stuck behind them.
console.log('... waiting for the e-mail queues to drain');
for (let quiet = 0; quiet < 3;) {
  await sleep(10_000);
  const busy = ['identity', 'mailer'].some((s) =>
    execFileSync('docker', ['logs', '--since', '20s', `fr-tech-local-${s}-1`], { encoding: 'utf8', maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'pipe'] }).includes('Retrying'));
  quiet = busy ? 0 : quiet + 1;
}
const P = await account('parallel');
const idP = userId(P);
const p1 = await issue(P, idP);
check('S4 the code mail arrived before the parallel test', !!p1.code);
console.log('... waiting 65 s for a fresh Gateway window');
await sleep(65_000);
const jars = Array.from({ length: 5 }, () => ({}));
const parallel = await Promise.all(jars.map((jar) => call('POST', '/Identity/SignIn/Code', { email: P, code: p1.code, rememberMe: false }, jar, browserId())));
const winners = parallel.filter((r) => r.status === 200).length;
const losers = parallel.filter((r) => r.status === 400 && r.json?.code === 'INVALID_SIGN_IN_CODE').length;
check('S4 five simultaneous uses of one code: exactly one wins, the rest are invalid',
  winners === 1 && losers === 4, parallel.map((r) => r.status).join(','));
check('S4 exactly one session was created', psql(`select count(*) from "UserSessions" where "UserId"='${idP}'`) === '1');

console.log('... waiting 65 s for a fresh Gateway window');
await sleep(65_000);
const statuses = [];
for (let i = 1; i <= 7; i++) {
  // the last entry is the one the Gateway believes; the first one is attacker-controlled and changes every time
  const r = await call('POST', '/Identity/SignIn/Code/Request', { email: `proof-xff-${RUN}-${i}@example.test` }, {}, browserId(),
    { 'X-Forwarded-For': `198.51.100.${i}, 203.0.113.77` });
  statuses.push(r.status);
}
check('S7 changing the extra X-Forwarded-For entries does not give a new bucket: 429 from the sixth request on',
  statuses.slice(0, 5).every((s) => s === 204) && statuses[5] === 429 && statuses[6] === 429, statuses.join(','));

console.log(failures === 0 ? '\nALL CHECKS PASSED' : `\n${failures} CHECK(S) FAILED`);
process.exitCode = failures === 0 ? 0 : 1;
void esc; void startedAt;
