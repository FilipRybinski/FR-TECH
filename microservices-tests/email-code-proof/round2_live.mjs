import { execFileSync } from 'node:child_process';
import {
  CODE_MAIL, PASSWORD, RUN, account, browserId, call, callPatient, check, emails, failures, issue, psql,
  request, startedAt, textPart, userId, verify, waitMails,
} from './proof-lib.mjs';
import { totp } from './totp.mjs';

function need(value, message) {
  if (!value) throw new Error(message);
  return value;
}

const activeSessions = (id) => psql(`select count(*) from "UserSessions" where "UserId"='${id}' and "RevokedAt" is null`);
const activeTokens = (id) => psql(`select count(*) from "RefreshTokens" where "UserId"='${id}' and "RevokedAt" is null`);
const passwordSignIn = (email, jar) => callPatient('POST', '/Identity/SignIn', { email, password: PASSWORD }, jar);
const refresh = (jar) => call('POST', '/Identity/Refresh', undefined, jar);

try {
  console.log('Revision:', execFileSync('git', ['rev-parse', 'HEAD'], { encoding: 'utf8' }).trim());
  for (const service of ['identity', 'mailer', 'gateway', 'notification']) {
    const container = `fr-tech-local-${service}-1`;
    const image = execFileSync('docker', ['inspect', '-f', '{{.Image}}', container], { encoding: 'utf8' }).trim();
    const revision = execFileSync('docker', ['image', 'inspect', '-f', '{{index .Config.Labels "org.opencontainers.image.revision"}}', image],
      { encoding: 'utf8' }).trim();
    console.log(`${service} ${image} ${revision}`);
  }

  const parallelEmail = await account('r2-parallel');
  const parallelId = userId(parallelEmail);
  const delivered = await issue(parallelEmail, parallelId);
  const code = need(delivered.code, 'Code mail did not arrive.');
  check('Request accepted and issued exactly once', delivered.r.status === 204 &&
    psql(`select count(*) from "SignInCodeRequests" where "UserId"='${parallelId}' and "IssuedAt" is not null`) === '1');
  check('PostgreSQL stores a 32-byte code hash and the deadline saved by Identity',
    psql(`select length(c."CodeHash")=32 and c."ExpiresAt"=r."ExpiresAt" and r."ExpiresAt"<=r."IssuedAt"+interval '10 minutes'
      from "SignInCodes" c join "SignInCodeRequests" r on r."Id"=c."RequestId" where c."UserId"='${parallelId}'`) === 't');
  const results = await Promise.all(Array.from({ length: 5 }, () =>
    call('POST', '/Identity/SignIn/Code', { email: parallelEmail, code }, {}, browserId())));
  check('One session from five simultaneous verifications', results.filter((result) => result.status === 200).length === 1
    && activeSessions(parallelId) === '1' && activeTokens(parallelId) === '1', results.map((result) => result.status).join('/'));

  const moving = await account('r2-moving');
  const movingId = userId(moving);
  const newAddress = `proof-r2-new-${RUN}@example.test`;
  emails.push(newAddress);
  const jar = {};
  need((await passwordSignIn(moving, jar)).status === 200, 'Password sign-in failed.');
  const pending = await call('POST', '/Identity/RequestEmailChange', { newEmail: newAddress, password: PASSWORD }, jar);
  need(pending.status === 204, `Address change request failed: ${pending.status}.`);
  const [changeMail] = await waitMails(newAddress, startedAt, 1, 25_000, null);
  const link = /https?:\/\/[^\s]+\/confirm-email-change\?[^\s]+/.exec(textPart(need(changeMail, 'Address confirmation mail did not arrive.')))?.[0];
  const token = need(new URL(need(link, 'No link in address confirmation mail.')).searchParams.get('token'), 'No token.');
  const movingCode = need((await issue(moving, movingId)).code, 'Code mail for the moving account did not arrive.');
  const refreshBefore = { ...jar };
  const newSession = {};
  const [confirmed, overlappingSignIn, overlappingRefresh] = await Promise.all([
    call('POST', '/Identity/ConfirmEmailChange', { token }),
    verify(moving, movingCode, newSession, browserId()),
    refresh({ ...jar }),
  ]);
  check('Concurrent address confirmation leaves zero active sessions and refresh tokens',
    confirmed.status === 200 && activeSessions(movingId) === '0' && activeTokens(movingId) === '0',
    `confirm=${confirmed.status}, code=${overlappingSignIn.status}, refresh=${overlappingRefresh.status}`);
  check('Old refresh token is expired after confirmation', (await refresh(refreshBefore)).status === 401);

  const twoFactor = await account('r2-twofactor');
  const twoFactorId = userId(twoFactor);
  const setupJar = {};
  need((await passwordSignIn(twoFactor, setupJar)).status === 200, '2FA setup sign-in failed.');
  const setup = await call('POST', '/Identity/TwoFactor/Setup', { password: PASSWORD }, setupJar);
  const secret = need(setup.json?.secret, 'No TOTP setup secret.');
  need((await call('POST', '/Identity/TwoFactor/Enable', { code: totp(secret) }, setupJar)).status === 200, '2FA activation failed.');
  const before = activeSessions(twoFactorId);
  const twoFactorJar = {};
  const twoFactorCode = need((await issue(twoFactor, twoFactorId)).code, '2FA account code mail did not arrive.');
  const step = await verify(twoFactor, twoFactorCode, twoFactorJar, browserId());
  check('First step sets no session cookie or row', step.json?.code === 'TWO_FACTOR_REQUIRED'
    && !twoFactorJar.token && !twoFactorJar.refresh_token && activeSessions(twoFactorId) === before);
  const completed = await call('POST', '/Identity/SignIn/TwoFactor', {
    challenge: need(step.json?.challenge, 'No TOTP challenge.'), code: totp(secret, Math.floor(Date.now() / 30_000) + 1),
  }, twoFactorJar);
  check('Second step signs in with the e-mail-code method', completed.status === 200 && !!twoFactorJar.token
    && psql(`select "Method" from "UserSessions" where "UserId"='${twoFactorId}' order by "CreatedAt" desc limit 1`) === 'email-code');

  const unknown = await request(`proof-r2-unknown-${RUN}@example.test`);
  check('Unknown address returns the same 204 and empty body', unknown.status === 204 && unknown.text === delivered.r.text,
    `${delivered.r.status}/${unknown.status}`);
  check('Exactly one code message delivered for the first account',
    (await waitMails(parallelEmail, startedAt, 1, 1000, CODE_MAIL)).length === 1);
} finally {
  // Only test-created addresses carry this run's random suffix.
  psql(`delete from "SignInCodeRequests" where "Email" like 'proof-r2-%-${RUN}@example.test'`);
}

process.exitCode = failures > 0 ? 1 : 0;
