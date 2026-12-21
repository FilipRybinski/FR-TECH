import { readdirSync } from 'node:fs';
import { basename } from 'node:path';

import { defineConfig } from '@hey-api/openapi-ts';

/**
 * API contracts from the backend's OpenAPI documents: one job per
 * `openapi/<service>.json` (written by `npm run api:spec`), output in
 * libs/shared/util-api-contracts/src/generated/<service>. Types and Zod Mini
 * schemas only; HTTP clients stay hand-written in the data-access libs.
 */
const outputRoot = 'libs/shared/util-api-contracts/src/generated';

const services = readdirSync('openapi')
  .filter((file) => file.endsWith('.json'))
  .map((file) => basename(file, '.json'))
  .sort();

export default defineConfig(
  services.map((service) => ({
    input: `./openapi/${service}.json`,
    output: {
      path: `${outputRoot}/${service}`,
      // Imported per file: @fr-tech/shared/util-api-contracts/<service>/types|zod.
      entryFile: false,
      clean: true,
      postProcess: [],
    },
    plugins: [
      '@hey-api/typescript',
      {
        name: 'zod',
        compatibilityVersion: 'mini',
        dates: { offset: true },
      },
    ],
  })),
);
