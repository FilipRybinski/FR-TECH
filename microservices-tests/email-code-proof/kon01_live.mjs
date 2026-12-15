import { execFileSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { account, browserId, call, check, failures, issue, PASSWORD, psql, textPart, userId, waitMails } from './proof-lib.mjs';

const git = (...args) => execFileSync('git', args, { encoding: 'utf8' }).trim();
const image = (service) => execFileSync('docker',
  ['inspect', '-f', '{{.Image}}', `fr-tech-local-${service}-1`], { encoding: 'utf8' }).trim();
const hash = (value) => createHash('sha256').update(value).digest('hex');
const signIn = (email, password, jar, browser) => call('POST', '/Identity/SignIn', { email, password }, jar, browser);

console.log('Revision:', git('rev-parse', 'HEAD'));
console.log('Working tree:', git('status', '--porcelain') || 'clean');
for (const service of ['identity', 'actiontokens', 'gateway', 'mailer']) {
  console.log(service, image(service));
}

const email = await account('kon01');
const id = userId(email);
if (!id) throw new Error('The confirmed test fixture was not created.');

try {
  const known = {};
  const signedIn = await signIn(email, PASSWORD, known);
  if (signedIn.status !== 200 || !known.browser_id) throw new Error(`Fixture sign-in: HTTP ${signedIn.status}.`);

  // Give the test account a pre-existing address lockout without making failed sign-in requests.
  psql(`insert into "SignInAttempts" ("Key", "FailedCount", "WindowStartedAt", "LockedUntil", "Reservations", "LockReservation")
    values ('${email}', 0, now() at time zone 'utc',
      (now() at time zone 'utc') + interval '5 minutes', array[0]::bigint[], null)
    on conflict ("Key") do update set "LockedUntil" = excluded."LockedUntil"`);
  const unknown = await signIn(email, PASSWORD, {}, browserId());
  check('An unknown browser uses the existing password lockout', unknown.status === 429 &&
    unknown.json?.code === 'TOO_MANY_ATTEMPTS' && Number(unknown.retryAfter) > 0, `HTTP ${unknown.status}`);
  const recognized = await signIn(email, PASSWORD, {}, known.browser_id);
  check('A recognized browser retains password access', recognized.status === 200, `HTTP ${recognized.status}`);

  const issued = await issue(email, id);
  check('An e-mail code arrives during the password lockout', issued.r.status === 204 && Boolean(issued.code));

  const resetRequestedAt = Date.now() - 1000;
  const forgot = await call('POST', '/Identity/ForgotPassword', { email });
  check('A password reset request is accepted during the lockout', forgot.status === 204, `HTTP ${forgot.status}`);
  const [resetMail] = await waitMails(email, resetRequestedAt, 1, 25_000, /reset hasła|password reset/i);
  const link = resetMail && /https?:\/\/[^\s]+\/reset-password\?[^\s<]+/.exec(textPart(resetMail))?.[0];
  const token = link && new URL(link).searchParams.get('token');
  if (!token) throw new Error('The test reset mail did not contain a reset token.');
  const newPassword = 'Aa1-' + randomBytes(18).toString('base64url');
  const reset = {};
  const incomingBrowser = browserId();
  const changed = await call('POST', '/Identity/ResetPassword', { token, password: newPassword }, reset, incomingBrowser);
  check('A completed reset issues only a fresh browser identifier', changed.status === 204 &&
    Boolean(reset.browser_id) && reset.browser_id !== incomingBrowser && !reset.token && !reset.refresh_token,
  `HTTP ${changed.status}`);

  if (reset.browser_id) {
    const stored = psql(`select "BrowserHash" from "KnownBrowsers" where "UserId" = '${id}'`);
    check('Only the reset browser remains known', stored === hash(reset.browser_id));
    const previous = await signIn(email, newPassword, {}, known.browser_id);
    check('The previous browser is now covered by the address lockout', previous.status === 429, `HTTP ${previous.status}`);
    const fresh = await signIn(email, newPassword, {}, reset.browser_id);
    check('The reset browser can sign in with the new password', fresh.status === 200, `HTTP ${fresh.status}`);
  }
} finally {
  psql(`delete from "SignInAttempts" where "Key" = '${email}' or "Key" like 'pw|b|${id.replaceAll('-', '')}|%'`);
  psql(`delete from "SignInCodeRequests" where "Email" = '${email}'`);
}

process.exitCode = failures > 0 ? 1 : 0;
