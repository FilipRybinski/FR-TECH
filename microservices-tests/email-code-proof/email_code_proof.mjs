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
import {
  ALERT_MAIL, CODE_MAIL, GATEWAY, PASSWORD, RUN, account, age, browserId, call, callPatient, check, codeOf, decodeSubject,
  failures, issue, mails, psql, request, row, sleep, startedAt, textPart, userId, verify, waitMails,
} from './proof-lib.mjs';

console.log('== run', RUN, new Date().toISOString());
console.log('images:', execFileSync('docker', ['ps', '--format', '{{.Names}} {{.Image}}'], { encoding: 'utf8' })
  .split('\n').filter((l) => /identity|mailer|gateway/.test(l)).join(' | '));
console.log('migration:', psql(`select "MigrationId" from "__EFMigrationsHistory" order by 1 desc limit 1`));
console.log('session method constraint:', psql(`select pg_get_constraintdef(oid) from pg_constraint where conname='CK_UserSessions_Method'`));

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
psql(`update "Identities" set "BlockedAt"=now() at time zone 'utc', "BlockReason"='proof', "AccessStamp"=gen_random_uuid() where "Id"='${idC}'`);
const jarC = {};
const blockedTry = await verify(C, blockedLater.code, jarC, browserId());
check('account blocked after the mail (stamp renewed): right code is refused as an invalid code, no session', blockedTry.status === 400 && blockedTry.json?.code === 'INVALID_SIGN_IN_CODE' && !Object.keys(jarC).some((k) => k !== 'browser_id'), `${blockedTry.status} ${blockedTry.json?.code ?? ''}`);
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
