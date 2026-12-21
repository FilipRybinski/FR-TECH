#!/usr/bin/env node
/**
 * Mocked e2e for the affected areas only (`apps/web-e2e/src/*.spec.ts`).
 *
 *   node tools/e2e-affected.mjs --base=<sha> [--dry-run]   run (or only print) the selected specs
 *   node tools/e2e-affected.mjs --verify                   every spec file has an entry in e2e-map.json
 *
 * `web-e2e` depends implicitly on `web`, so Nx always calls it affected. Instead the changed files
 * and the Nx project graph decide: a spec list per `scope:*` tag (tools/e2e-map.json) plus the
 * cross-cutting specs. The full suite runs when the change can reach every screen: a shared or
 * util project, the app shell, the e2e support code or config, a project without a map entry,
 * or a file outside every project (tsconfig.base.json, package-lock.json, ...).
 * Live specs (src/live, LIVE_E2E=1) are never run here.
 */
import { execFileSync, execSync, spawnSync } from 'node:child_process';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

/** console.log is banned by lint; stdout is the output of these tools. */
const log = (text) => process.stdout.write(`${text}\n`);

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
process.chdir(root);

const SPEC_DIR = 'apps/web-e2e/src';
const E2E_PROJECT = 'web-e2e';
const APP_PROJECT = 'web';
/** Files outside every project that cannot change what the mocked e2e sees. */
const IRRELEVANT = [
  /^tools\//,
  /^docker\//,
  /^openapi\//,
  /^\.husky\//,
  /\.md$/,
  /^(\.gitignore|\.prettierignore|\.prettierrc|\.dockerignore|Dockerfile)$/,
  /^(knip\.config\.ts|\.dependency-cruiser\.cjs|commitlint\.config\.mjs|lint-staged\.config\.mjs)$/,
];

const { always, scopes } = JSON.parse(
  readFileSync(resolve(root, 'tools/e2e-map.json'), 'utf8'),
);

const specsOnDisk = () =>
  readdirSync(resolve(root, SPEC_DIR))
    .filter((name) => name.endsWith('.spec.ts'))
    .sort();

function verify() {
  const listed = new Set([...always, ...Object.values(scopes).flat()]);
  const problems = [];
  for (const spec of specsOnDisk()) {
    if (!listed.has(spec)) {
      problems.push(
        `${spec}: not in tools/e2e-map.json (add it to a scope or to "always")`,
      );
    }
  }
  for (const spec of listed) {
    if (!existsSync(resolve(root, SPEC_DIR, spec))) {
      problems.push(
        `${spec}: listed in tools/e2e-map.json but the file does not exist`,
      );
    }
  }
  if (problems.length > 0) {
    console.error(problems.join('\n'));
    process.exit(1);
  }
  log(`e2e-map.json covers all ${specsOnDisk().length} spec files.`);
}

const lines = (command, args) =>
  execFileSync(command, args, { encoding: 'utf8', maxBuffer: 1 << 26 })
    .split(/\r?\n/)
    .filter(Boolean);

const nx = (...args) =>
  execSync(`npx nx ${args.join(' ')}`, {
    encoding: 'utf8',
    maxBuffer: 1 << 26,
    stdio: ['ignore', 'pipe', 'inherit'],
  });

function changedFiles(base) {
  // Paths relative to frontend/: git runs inside it and --relative drops everything outside.
  const tracked = lines('git', ['diff', '--name-only', '--relative', base]);
  const untracked = lines('git', [
    'ls-files',
    '--others',
    '--exclude-standard',
  ]);
  return [...new Set([...tracked, ...untracked])].sort();
}

function select(base) {
  const nodes = JSON.parse(nx('graph', '--print')).graph.nodes;
  const affected = JSON.parse(
    nx('show', 'projects', '--affected', `--base=${base}`, '--json'),
  );
  const scopeOf = (name) =>
    (nodes[name]?.data.tags ?? []).find((tag) => tag.startsWith('scope:'));
  const tagsOf = (name) => nodes[name]?.data.tags ?? [];
  const projectOf = (file) =>
    Object.entries(nodes)
      .filter(([, node]) => file.startsWith(`${node.data.root}/`))
      .sort((a, b) => b[1].data.root.length - a[1].data.root.length)[0]?.[0];

  const reasons = [];
  const specs = new Set();

  for (const file of changedFiles(base)) {
    if (file.startsWith(`${SPEC_DIR}/live/`)) continue;
    const project = projectOf(file);
    if (project === E2E_PROJECT) {
      const spec = file.slice(SPEC_DIR.length + 1);
      if (file.startsWith(`${SPEC_DIR}/`) && /^[^/]+\.spec\.ts$/.test(spec)) {
        if (existsSync(resolve(root, file))) specs.add(spec);
      } else {
        reasons.push(`${file}: e2e support or config`);
      }
    } else if (project === APP_PROJECT) {
      reasons.push(`${file}: app shell`);
    } else if (
      project === undefined &&
      !IRRELEVANT.some((rule) => rule.test(file))
    ) {
      reasons.push(`${file}: outside every project`);
    }
  }

  for (const name of affected) {
    if (name === APP_PROJECT || name === E2E_PROJECT) continue;
    const tags = tagsOf(name);
    const scope = scopeOf(name);
    if (tags.includes('scope:shared') || tags.includes('type:util')) {
      reasons.push(`${name}: shared or util project affected`);
    } else if (scope === undefined || scopes[scope] === undefined) {
      reasons.push(`${name}: no e2e map entry for ${scope ?? 'any scope'}`);
    } else {
      for (const spec of scopes[scope]) specs.add(spec);
    }
  }
  return {
    reasons,
    specs: [...new Set([...specs, ...always])].sort(),
    selected: specs.size,
  };
}

function run(base, dryRun) {
  verify();
  const { reasons, specs, selected } = select(base);
  let args;
  if (reasons.length > 0) {
    log(`Full e2e suite, because:\n  ${reasons.join('\n  ')}`);
    args = ['nx', 'e2e', E2E_PROJECT];
  } else if (selected === 0) {
    log('No affected area: e2e skipped.');
    return;
  } else {
    log(`Affected e2e specs (${specs.length}):\n  ${specs.join('\n  ')}`);
    args = [
      'nx',
      'e2e',
      E2E_PROJECT,
      ...specs.map((spec) => `${SPEC_DIR}/${spec}`),
    ];
  }
  if (dryRun) return;
  const result = spawnSync(`npx ${args.join(' ')}`, {
    stdio: 'inherit',
    shell: true,
  });
  process.exit(result.status ?? 1);
}

const flags = process.argv.slice(2);
if (flags.includes('--verify')) {
  verify();
} else {
  const base = flags
    .find((flag) => flag.startsWith('--base='))
    ?.slice('--base='.length);
  if (!base) {
    console.error(
      'Usage: e2e-affected.mjs --base=<sha> [--dry-run] | --verify',
    );
    process.exit(2);
  }
  run(base, flags.includes('--dry-run'));
}
