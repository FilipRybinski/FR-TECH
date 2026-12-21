import { execFileSync, spawnSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const network = `fr-tech-proxy-proof-${randomBytes(4).toString('hex')}`;
const containerNames = [];
const run = (...args) => execFileSync('docker', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const name = (part) => `${network}-${part}`;

function container(part, args) {
  const label = name(part);
  run('run', '-d', '--name', label, '--network', network, '--network-alias', part, ...args);
  containerNames.unshift(label);
  return label;
}

const ip = (label) => JSON.parse(run('inspect', label))[0].NetworkSettings.Networks[network].IPAddress;

const edgeConfig = `pid /tmp/edge.pid;
error_log stderr;
events {}
http {
    server {
        listen 8080;
        location / {
            proxy_set_header Host $host;
            proxy_set_header X-Forwarded-For $remote_addr;
            proxy_set_header X-Forwarded-Proto $scheme;
            proxy_pass http://frontend:8080;
        }
    }
}`;

const requests = `const count = Number(process.argv[1]);
const replies = [];
for (let i = 0; i < count; i++) {
  const response = await fetch('http://edge:8080/Identity/SignIn/Code/Request', {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email: 'fixture@example.test' })
  });
  replies.push([response.status, response.status === 200 ? await response.text() : response.headers.get('retry-after')]);
}
console.log(JSON.stringify(replies));`;

let created = false;
const edgeFile = join(tmpdir(), `${network}.conf`);
try {
  run('network', 'create', network);
  created = true;
  const backend = `require('node:http').createServer((req, res) => res.end(req.headers['x-forwarded-for'] ?? '')).listen(8080, '0.0.0.0');`;
  container('backend', ['node:22-alpine', 'node', '-e', backend]);
  const web = container('frontend', ['-e', 'API_UPSTREAM=http://gateway:8080', '-e', 'DNS_RESOLVER=127.0.0.11', 'fr-tech/web:local']);
  writeFileSync(edgeFile, edgeConfig, { flag: 'wx' });
  const edge = name('edge');
  run('create', '--name', edge, '--network', network, '--network-alias', 'edge',
    '--entrypoint', 'nginx', 'fr-tech/web:local', '-c', '/tmp/edge.conf', '-g', 'daemon off;');
  containerNames.unshift(edge);
  run('cp', edgeFile, `${edge}:/tmp/edge.conf`);
  run('start', edge);
  const clusters = ['Identity', 'FeatureFlags', 'Notification', 'Mailer', 'PhotoDrop'].flatMap((service) =>
    ['-e', `ReverseProxy__Clusters__${service}Cluster__Destinations__destination1__Address=http://backend:8080`]);
  container('gateway', ['-e', 'ASPNETCORE_ENVIRONMENT=Production', ...clusters,
    '-e', 'ForwardedHeadersConfiguration__ForwardLimit=2', '-e', `ForwardedHeadersConfiguration__TrustedProxies__0=${ip(web)}`,
    '-e', `ForwardedHeadersConfiguration__TrustedProxies__1=${ip(edge)}`, 'fr-tech/gateway:local']);
  const first = container('client-a', ['node:22-alpine', 'sleep', '180']);
  const second = container('client-b', ['node:22-alpine', 'sleep', '180']);
  await sleep(3500);
  const a = JSON.parse(run('exec', first, 'node', '--input-type=module', '-e', requests, '6'));
  const b = JSON.parse(run('exec', second, 'node', '--input-type=module', '-e', requests, '1'));
  if (!a.slice(0, 5).every(([status, address]) => status === 200 && address === ip(first))
    || a[5][0] !== 429 || Number(a[5][1]) < 1 || b[0][0] !== 200 || b[0][1] !== ip(second)) {
    throw new Error(`Unexpected proxy proof results: ${JSON.stringify({ a, b })}`);
  }
  console.log('PASS  Client → edge nginx → app nginx → Gateway → downstream service. Both client addresses survive the chain.');
  console.log(`PASS  Independent rate limits: first client ${a.map(([status]) => status).join('/')}; second client ${b[0][0]}.`);
  console.log('Local HTTP only. Production TLS and addresses require the deployment check.');
} catch (error) {
  for (const part of ['edge', 'frontend', 'gateway']) {
    if (containerNames.includes(name(part))) {
      const { stdout, stderr } = spawnSync('docker', ['logs', name(part)], { encoding: 'utf8' });
      console.error(part, `${stdout}\n${stderr}`.trim().split('\n').slice(-10).join('\n'));
    }
  }
  throw error;
} finally {
  for (const label of containerNames) run('rm', '-f', label);
  if (created) run('network', 'rm', network);
  try { unlinkSync(edgeFile); } catch (error) { if (error.code !== 'ENOENT') throw error; }
}
