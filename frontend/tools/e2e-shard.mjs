#!/usr/bin/env node
/**
 * Full mocked e2e suite split over N parallel Playwright processes (before production).
 *
 *   npm run e2e:shard -- --shards=3      (default 2)
 *
 * Builds and serves the production build once (nx run web:serve-static, which Playwright reuses),
 * runs `playwright test --shard=i/N` per process with blob reports, merges them into one HTML
 * report (test-output/report) and fails when a shard failed or the merged number of tests differs
 * from `playwright test --list`. The server is stopped on every exit path.
 * The live suite (LIVE_E2E=1: one stack, shared mailbox, per-IP limits) is never sharded.
 */
import { spawn, spawnSync } from 'node:child_process';
import { mkdirSync, readFileSync, rmSync } from 'node:fs';
import { availableParallelism } from 'node:os';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

/** console.log is banned by lint; stdout is the output of these tools. */
const log = (text) => process.stdout.write(`${text}\n`);

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
process.chdir(root);

const CONFIG = 'apps/web-e2e/playwright.config.mts';
const URL_READY = 'http://localhost:4200';
const REPORT_DIR = 'test-output/report';
const MERGED_JSON = 'test-output/merged.json';

const shardsFlag = process.argv.find((arg) => arg.startsWith('--shards='));
const shards = shardsFlag ? Number(shardsFlag.slice('--shards='.length)) : 2;
if (!Number.isInteger(shards) || shards < 1) {
  console.error('--shards must be a positive integer');
  process.exit(2);
}
const workers = Math.max(1, Math.floor(availableParallelism() / 2 / shards));

/** One command string (not an args array) so `shell: true` does not trigger DEP0190. */
const run = (args, env = {}) =>
  spawn(`npx ${args.join(' ')}`, {
    stdio: 'inherit',
    shell: true,
    env: { ...process.env, ...env },
  });
const exitCode = (child) =>
  new Promise((done) => child.on('exit', (code) => done(code ?? 1)));

async function isUp() {
  try {
    return (await fetch(URL_READY)).ok;
  } catch {
    return false;
  }
}

function stop(child) {
  if (child.exitCode !== null || child.pid === undefined) return;
  if (process.platform === 'win32') {
    spawnSync('taskkill', ['/pid', String(child.pid), '/T', '/F'], {
      stdio: 'ignore',
    });
  } else {
    child.kill('SIGTERM');
  }
}

async function main() {
  const expected = Number(
    /Total: (\d+) tests/.exec(
      spawnSync(`npx playwright test -c ${CONFIG} --list`, {
        encoding: 'utf8',
        shell: true,
        env: { ...process.env, E2E_WORKERS: '1' },
      }).stdout,
    )?.[1],
  );
  if (!expected)
    throw new Error(
      'could not read the test count from `playwright test --list`',
    );

  for (const dir of ['blob-report', 'test-output'])
    rmSync(dir, { recursive: true, force: true });
  mkdirSync('blob-report', { recursive: true });

  let server;
  if (await isUp()) {
    log(`Reusing the server already running on ${URL_READY}.`);
  } else {
    log('Building and serving the production build once...');
    server = run(['nx', 'run', 'web:serve-static', '--outputStyle=static']);
    for (let i = 0; i < 300 && !(await isUp()); i++) {
      if (server.exitCode !== null)
        throw new Error('web:serve-static exited early');
      await new Promise((r) => setTimeout(r, 2000));
    }
    if (!(await isUp()))
      throw new Error(`${URL_READY} did not come up in time`);
  }

  try {
    log(
      `Running ${expected} tests in ${shards} shards, ${workers} workers each.`,
    );
    const codes = await Promise.all(
      Array.from({ length: shards }, (_, index) =>
        exitCode(
          run(
            [
              'playwright',
              'test',
              '-c',
              CONFIG,
              `--shard=${index + 1}/${shards}`,
              '--reporter=blob',
              `--output=test-output/shard-${index + 1}`,
            ],
            {
              PLAYWRIGHT_BLOB_OUTPUT_FILE: `blob-report/shard-${index + 1}.zip`,
              E2E_WORKERS: String(workers),
            },
          ),
        ),
      ),
    );

    const merge = await exitCode(
      run(
        [
          'playwright',
          'merge-reports',
          '--reporter=html,list,json',
          'blob-report',
        ],
        {
          PLAYWRIGHT_HTML_REPORT: REPORT_DIR,
          PLAYWRIGHT_HTML_OPEN: 'never',
          PLAYWRIGHT_JSON_OUTPUT_NAME: MERGED_JSON,
        },
      ),
    );

    const { stats } = JSON.parse(readFileSync(MERGED_JSON, 'utf8'));
    const total =
      stats.expected + stats.unexpected + stats.flaky + stats.skipped;
    log(
      `\nMerged: ${total} tests (expected ${expected}); passed ${stats.expected}, failed ${stats.unexpected}, flaky ${stats.flaky}, skipped ${stats.skipped}.`,
    );
    log(`HTML report: ${REPORT_DIR}`);
    const problems = [];
    codes.forEach(
      (code, i) =>
        code !== 0 && problems.push(`shard ${i + 1} exited with ${code}`),
    );
    if (merge !== 0) problems.push(`merge-reports exited with ${merge}`);
    if (total !== expected)
      problems.push(`merged ${total} tests, expected ${expected}`);
    if (stats.unexpected > 0) problems.push(`${stats.unexpected} failed tests`);
    if (problems.length > 0) {
      console.error(`e2e:shard FAILED:\n  ${problems.join('\n  ')}`);
      return 1;
    }
    log('e2e:shard OK');
    return 0;
  } finally {
    if (server) stop(server);
  }
}

main().then(
  (code) => process.exit(code),
  (error) => {
    console.error(error.message);
    process.exit(1);
  },
);
