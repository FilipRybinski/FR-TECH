import type { KnipConfig } from 'knip';

/**
 * Knip: unused files, exports and npm dependencies (`npm run knip`).
 * Library public APIs (src/index.ts) are not entries on purpose: an export
 * nobody imports is reported, so dead API does not pile up.
 */
const config: KnipConfig = {
  entry: [
    '.storybook/{main,preview,*.stories}.ts',
    'apps/web/src/**/*.spec.ts',
    'apps/web-e2e/playwright.config.mts',
    // Live suite against the Docker stack (LIVE_E2E=1): run by Playwright, not imported.
    'apps/web-e2e/src/live/*.live.ts',
    'apps/web/capacitor.config.ts',
    // Command-line helpers (check:affected, e2e:affected, e2e:shard): run by npm scripts.
    'tools/*.mjs',
    'libs/*/*/src/**/*.spec.ts',
    'libs/*/*/src/test-setup.ts',
    'libs/*/*/vite.config.mts',
    // Vendored zard/ui (zard-cli): its imports count, its exports are not ours.
    'libs/shared/ui/src/lib/{components,core,services,utils,blocks}/**/*.ts!',
    // Global CSS: its @import / @plugin lines use npm packages.
    'libs/shared/theme/src/index.css',
    // Generated API contracts (npm run api:generate): the whole backend
    // contract on purpose, not only what the app imports today.
    'libs/shared/util-api-contracts/src/generated/**/*.gen.ts',
  ],
  project: ['apps/**/*.{ts,mts}', 'libs/**/*.{ts,mts,css}'],
  compilers: {
    // Tailwind v4 CSS: turn @import / @plugin of packages into imports.
    css: (text: string) =>
      [...text.matchAll(/@(?:import|plugin)\s+['"]([^'"]+)['"]/g)]
        .map(([, source]) => `import '${source}';`)
        .join('\n'),
  },
  ignoreIssues: {
    // Hey API names each response schema twice (`zGetXResponse = zXDto`).
    'libs/shared/util-api-contracts/src/generated/**': [
      'duplicates',
      'exports',
      'types',
    ],
  },
  ignoreDependencies: [
    // IDE plugin (Angular Language Service), not imported.
    '@angular/language-service',
    // `ng add` schematic that set up the service worker (ngsw-config.json).
    '@angular/pwa',
    // Runtime helpers for Vitest/rolldown, added by @nx/angular.
    '@oxc-project/runtime',
    // Loaded by Nx ESLint presets (flat/angular, playwright) and the Nx graph.
    '@typescript-eslint/utils',
    'angular-eslint',
    'eslint-plugin-playwright',
    '@nx/js',
    // Capacitor native platforms, used by the Gradle / Xcode projects
    // (apps/web/android, apps/web/ios), not by TypeScript.
    '@capacitor/android',
    '@capacitor/ios',
    // Run by the Husky commit-msg hook after `cd frontend`, which Knip's
    // Husky plugin does not follow.
    '@commitlint/cli',
  ],
};

export default config;
