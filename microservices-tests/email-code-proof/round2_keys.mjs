import { execFileSync, spawnSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { totp } from './totp.mjs';

const name = `fr-tech-keys-proof-${randomBytes(4).toString('hex')}`;
const pg = `${name}-postgres`;
const volume = `${name}-ring`;
const email = 'key-proof@example.test';
const secretValue = () => randomBytes(32).toString('base64url');
const dbPassword = secretValue();
const password = `Aa1-${secretValue()}`;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const containers = new Set();
const docker = (args, { env = {}, input } = {}) => execFileSync('docker', args, {
  encoding: 'utf8', env: { ...process.env, ...env }, input, stdio: [input ? 'pipe' : 'ignore', 'pipe', 'pipe'],
}).trim();

function assert(ok, message) {
  if (!ok) throw new Error(message);
}

function start(label, extra, image, env) {
  docker(['run', '-d', '--name', label, '--network', name, ...Object.keys(env).flatMap((key) => ['-e', key]), ...extra, image], { env });
  containers.add(label);
}

function remove(label) {
  docker(['rm', '-f', label]);
  containers.delete(label);
}

const sql = (statement) => docker(['exec', pg, 'psql', '-XAt', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', 'proof', '-c', statement]);
const keys = () => sql('select count(*) from "DataProtectionKeys"');
const settings = {
  PostgresConfiguration__connectionString: `Host=${pg};Database=proof;Username=postgres;Password=${dbPassword};`,
  InternalGrpcConfiguration__IdentityAddress: 'http://127.0.0.1:8081',
  InternalGrpcConfiguration__ActionTokensAddress: 'http://127.0.0.1:8081',
  ExternalAuthorizationConfiguration__issuer: 'fixture-external',
  ExternalAuthorizationConfiguration__audience: 'fixture-web',
  ExternalAuthorizationConfiguration__signingKey: secretValue(),
  InternalAuthorizationConfiguration__issuer: 'fixture-internal',
  InternalAuthorizationConfiguration__audience: 'fixture-backend',
  InternalAuthorizationConfiguration__signingKey: secretValue(),
  SignInCodeIssuerAuthorizationConfiguration__SigningKey: secretValue(),
  CookieSettingsConfiguration__Path: '/',
  RabbitMqConfiguration__Host: '',
  GoogleLoginConfiguration__Enabled: 'false',
  Kestrel__Endpoints__Http__Url: 'http://0.0.0.0:8080',
  Kestrel__Endpoints__Http__Protocols: 'Http1',
  Kestrel__Endpoints__Grpc__Url: 'http://0.0.0.0:8081',
  Kestrel__Endpoints__Grpc__Protocols: 'Http2',
};

function identity(suffix, mode, external = false) {
  const label = `${name}-${suffix}`;
  const mount = external ? ['-v', `${volume}:/proof-keys`] : [];
  start(label, ['-p', '127.0.0.1::8080', ...mount], 'fr-tech/identity:local', {
    ...settings,
    ASPNETCORE_ENVIRONMENT: mode,
    GoogleLoginConfiguration__KeyDirectory: external ? '/proof-keys' : '',
  });
  return label;
}

async function waitFor(check, limitMs = 30_000) {
  const end = Date.now() + limitMs;
  while (Date.now() < end) {
    try { if (await check()) return true; } catch { /* the service is still starting */ }
    await sleep(500);
  }
  return false;
}

function api(label) {
  const host = `http://${docker(['port', label, '8080/tcp'])}`;
  return async (path, body, jar = {}) => {
    const response = await fetch(host + '/Identity/' + path, {
      method: body === undefined ? 'GET' : 'POST',
      headers: { 'content-type': 'application/json', cookie: Object.entries(jar).map(([key, value]) => `${key}=${value}`).join('; ') },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(3000),
    });
    for (const header of response.headers.getSetCookie()) {
      const pair = header.split(';')[0];
      const separator = pair.indexOf('=');
      jar[pair.slice(0, separator)] = pair.slice(separator + 1);
    }
    const raw = await response.text();
    return { status: response.status, data: raw ? JSON.parse(raw) : null };
  };
}

let networkCreated = false;
let volumeCreated = false;
try {
  docker(['network', 'create', name]);
  networkCreated = true;
  docker(['volume', 'create', volume]);
  volumeCreated = true;
  start(pg, [], 'postgres:17', { POSTGRES_PASSWORD: dbPassword, POSTGRES_DB: 'proof' });
  assert(await waitFor(() => sql('select 1') === '1'), 'Fixture database did not start.');

  const development = identity('development', 'Development');
  const before = api(development);
  assert(await waitFor(async () => (await before('Google/Available')).status === 200), 'Development Identity did not start.');
  const created = await before('SignUp', { email, password, acceptTerms: true, language: 'en' });
  assert([200, 201, 204].includes(created.status), `Fixture signup returned ${created.status}.`);
  sql(`update "Identities" set "EmailConfirmedAt"=now() at time zone 'utc' where "Email"='${email}'`);
  const jar = {};
  assert((await before('SignIn', { email, password }, jar)).status === 200 && jar.token, 'Fixture password sign-in failed.');
  const setup = await before('TwoFactor/Setup', { password }, jar);
  const secret = setup.data?.secret;
  assert(secret && (await before('TwoFactor/Enable', { code: totp(secret) }, jar)).status === 200, 'Fixture TOTP enrollment failed.');
  remove(development);

  const exported = sql(`select json_agg(json_build_object('name',"FriendlyName",'xml',"Xml")) from "DataProtectionKeys"`);
  const count = Number(keys());
  assert(count > 0, 'No keys were created in the fixture database.');
  const uid = docker(['run', '--rm', '--entrypoint', 'id', 'fr-tech/identity:local', '-u']);
  const store = `const fs = require('node:fs'); const uid = Number(process.argv[1]);
    for (const entry of JSON.parse(fs.readFileSync(0, 'utf8'))) {
      if (!/^[a-zA-Z0-9._-]+$/.test(entry.name)) throw Error('Invalid key file name');
      const file = '/keys/' + entry.name + '.xml';
      fs.writeFileSync(file, entry.xml, {flag: 'wx', mode: 0o600});
      fs.chownSync(file, uid, uid);
    }
    fs.chownSync('/keys', uid, uid);
    fs.chmodSync('/keys', 0o700);`;
  docker(['run', '--rm', '-i', '-v', `${volume}:/keys`, 'node:22-alpine', 'node', '-e', store, uid], { input: exported });
  sql('delete from "DataProtectionKeys"');
  console.log(`PASS  Exported ${count} key(s) to a separate volume. Fixture database key table is empty.`);

  const rejected = identity('missing-directory', 'Production');
  assert(await waitFor(() => docker(['inspect', '-f', '{{.State.Status}}', rejected]) === 'exited'), 'Production did not reject missing key directory.');
  // The host writes an unhandled startup exception on stderr, read it without exposing generated credentials.
  const { stdout, stderr } = spawnSync('docker', ['logs', rejected], { encoding: 'utf8' });
  const status = docker(['inspect', '-f', '{{.State.ExitCode}}', rejected]);
  assert(status !== '0' && `${stdout}\n${stderr}`.includes('GoogleLoginConfiguration:KeyDirectory must point'),
    'Production did not report the expected key-directory error.');
  console.log('PASS  Production Identity exits with no KeyDirectory.');
  remove(rejected);

  const production = identity('production', 'Production', true);
  let after = api(production);
  assert(await waitFor(async () => (await after('Google/Available')).status === 200), 'Production Identity with the exported ring did not start.');
  let step = Math.floor(Date.now() / 30_000) + 1;
  async function checkTotp() {
    const jarAfter = {};
    const start = await after('SignIn', { email, password }, jarAfter);
    assert(start.data?.code === 'TWO_FACTOR_REQUIRED' && !jarAfter.token, 'Expected a TOTP challenge without a session.');
    const result = await after('SignIn/TwoFactor', { challenge: start.data.challenge, code: totp(secret, step) }, jarAfter);
    assert(result.status === 200 && jarAfter.token, `Existing TOTP could not be verified after moving keys: ${result.status}.`);
  }
  await checkTotp();
  docker(['restart', production]);
  after = api(production);
  assert(await waitFor(async () => (await after('Google/Available')).status === 200), 'Production Identity did not restart.');
  while (Math.floor(Date.now() / 30_000) + 1 <= step) await sleep(500);
  step = Math.floor(Date.now() / 30_000) + 1;
  await checkTotp();
  assert(keys() === '0', 'Production wrote keys to the fixture database.');
  console.log('PASS  The original TOTP enrolment works after the move and after a second restart. Fixture database key table stays empty.');
} catch (error) {
  for (const label of containers) {
    if (label === pg) continue;
    const { stdout, stderr } = spawnSync('docker', ['logs', label], { encoding: 'utf8' });
    const diagnostic = `${stdout}\n${stderr}`.split('\n')
      .filter((line) => /Exception|Now listening|Application started|Hosting environment|FAILURE/.test(line))
      .map((line) => line.replaceAll(dbPassword, '[fixture password]'));
    console.error(label, diagnostic.slice(-10).join('\n'));
  }
  throw error;
} finally {
  for (const label of [...containers].reverse()) remove(label);
  if (volumeCreated) docker(['volume', 'rm', volume]);
  if (networkCreated) docker(['network', 'rm', name]);
}
