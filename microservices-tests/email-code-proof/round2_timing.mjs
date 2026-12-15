import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { RUN, account, check, failures, psql } from './proof-lib.mjs';

const median = (series) => [...series].sort((a, b) => a - b)[Math.floor(series.length / 2)];
const magnitude = (a, b) => {
  let score = 0;
  for (const x of a) for (const y of b) score += x > y ? 1 : x === y ? 0.5 : 0;
  const center = a.length * b.length / 2;
  return Math.abs(score - center) / Math.sqrt(center * (a.length + b.length + 1) / 6);
};

try {
  const confirmed = await account('r2-timing-confirmed');
  const unconfirmed = await account('r2-timing-unconfirmed', { confirmed: false });
  const output = execFileSync('docker', ['run', '--rm', '-i', '--network', 'fr-tech-local_default',
    '-e', 'TARGET=http://identity:8080', '-e', `KNOWN_CONFIRMED=${confirmed}`, '-e', `KNOWN_UNCONFIRMED=${unconfirmed}`,
    '-e', 'SAMPLES=150', 'node:22-alpine', 'node', '--input-type=module', '-'],
  { input: readFileSync(new URL('./timing_probe.mjs', import.meta.url)), encoding: 'utf8' });
  for (const [endpoint, { knownMs, unknownMs, statuses }] of Object.entries(JSON.parse(output))) {
    const known = median(knownMs);
    const unknown = median(unknownMs);
    const delta = Math.abs(known - unknown);
    const z = magnitude(knownMs, unknownMs);
    check(`${endpoint}: status ${statuses.join('/')}, known ${known.toFixed(2)} ms, unknown ${unknown.toFixed(2)} ms`,
      statuses.length === 1 && statuses[0] === 204 && (z < 3 || delta < 0.5),
      `n=${knownMs.length}+${unknownMs.length}, |z|=${z.toFixed(2)}, median gap ${delta.toFixed(2)} ms`);
  }
} finally {
  psql(`delete from "SignInCodeRequests" where "Email" like 'proof-r2-timing-%-${RUN}@example.test'`);
}

process.exitCode = failures > 0 ? 1 : 0;
