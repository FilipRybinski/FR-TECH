#!/usr/bin/env node
/**
 * Base commit for "affected" runs on `develop` (no branches: `nx affected --base=develop`
 * would see only uncommitted changes after a commit).
 *
 *   node tools/affected-base.mjs          print the base sha, or nothing when there is none
 *   node tools/affected-base.mjs --run    `npm run check:affected` (checks since the last green run)
 *   node tools/affected-base.mjs --mark   record HEAD as the last green commit (clean tree only)
 *
 * The base is the local ref `refs/fr-tech/last-green` (never pushed). Without it, or when it is
 * not an ancestor of HEAD, everything runs: the full `npm run check` and the full e2e suite.
 */
import { execFileSync, spawnSync } from 'node:child_process';

const REF = 'refs/fr-tech/last-green';

/** console.log is banned by lint; stdout is the output of these tools. */
const log = (text) => process.stdout.write(`${text}\n`);

const git = (...args) =>
  execFileSync('git', args, {
    encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'ignore'],
  }).trim();

function lastGreen() {
  try {
    const sha = git('rev-parse', '--verify', '--quiet', REF);
    git('merge-base', '--is-ancestor', sha, 'HEAD');
    return sha;
  } catch {
    return null;
  }
}

function mark() {
  if (git('status', '--porcelain') !== '') {
    log(
      `last-green not updated: the working tree is not clean (${REF} unchanged).`,
    );
    return;
  }
  git('update-ref', REF, 'HEAD');
  log(`last-green updated: ${git('rev-parse', '--short', 'HEAD')} (${REF}).`);
}

function step(label, command) {
  log(`\n=== ${label}: ${command}`);
  const result = spawnSync(command, { stdio: 'inherit', shell: true });
  if (result.status !== 0) {
    console.error(
      `\ncheck:affected failed at "${label}"; last-green not updated.`,
    );
    process.exit(result.status ?? 1);
  }
}

function run() {
  const base = lastGreen();
  if (base === null) {
    log(`No usable ${REF}: full run (npm run check, full e2e).`);
    step('check', 'npm run check');
    step('e2e', 'npx nx e2e web-e2e');
  } else {
    log(
      `Base: ${base.slice(0, 7)} (${REF}); uncommitted changes are included.`,
    );
    step('format', `npx nx format:check --base=${base}`);
    step(
      'lint test typecheck build',
      `npx nx affected -t lint test typecheck build --base=${base}`,
    );
    step('deps', 'npm run deps');
    step('knip', 'npm run knip');
    step('e2e', `node tools/e2e-affected.mjs --base=${base}`);
  }
  mark();
}

const arg = process.argv[2];
if (arg === '--run') run();
else if (arg === '--mark') mark();
else if (arg === undefined) {
  const base = lastGreen();
  if (base !== null) log(base);
} else {
  console.error(`Unknown argument: ${arg}`);
  process.exit(2);
}
