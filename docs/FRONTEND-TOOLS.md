# FR-TECH frontend tools

The reference point is Angular 22.3, Nx 24.1 and Vitest 4.1 from the [frontend manifest](../frontend/package.json) and `@angular/build:application` from the [web configuration](../frontend/apps/web/project.json).

## Tests and documentation

- **fast-check in Vitest.** Complements example tests with data generation and counterexample shrinking. Suitable for checking properties such as reversibility of a conversion or idempotence of a normalization. `fc.assert(fc.property(...))` works in a regular Vitest test. The `@fast-check/vitest` adapter provides `test.prop`. The upstream manifest declares Vitest 4.1 and 5. When choosing the adapter, check the range in the released version of the package. [fast-check 4 tutorial](https://v4.fast-check.dev/docs/tutorials/quick-start/) · [Adapter manifest](https://github.com/dubzzz/fast-check/blob/main/packages/vitest/package.json)
- **Compodoc.** Generates static Angular documentation, with support for Angular 22 and standalone components. In Nx you can point it at a separate `tsconfig.docs.json` that covers the application and libraries and excludes tests. Node 24, which is within the range tested by Compodoc, fits for running it locally. [Angular support](https://compodoc.app/guides/getting-started.html) · [Installation and configuration](https://compodoc.app/guides/installation.html)

## Dates and phone numbers

- **date-fns.** Useful where logic needs calendar calculations, intervals or parsing. Pick functions that match the semantics of the data, especially when the local day or a daylight saving time transition matters. Version 4 supports an explicit zone context through `@date-fns/tz`; a plain import of functions from `date-fns` uses the context of the passed date. [date-fns](https://github.com/date-fns/date-fns) · [Time zones](https://github.com/date-fns/date-fns/blob/main/pkgs/core/docs/timeZones.md)
- **libphonenumber-js.** Worth introducing when parsing and formatting international numbers is required. The library supports the E.164 format and distinguishes a possible-length check from digit validation. The `min` metadata variant covers basic parsing and formatting, and `max` provides more precise validation rules and number type detection. [libphonenumber-js documentation](https://github.com/catamphetamine/libphonenumber-js/blob/master/README.md)

## Performance measurements

- **esbuild analyzer.** The build `npx nx build web --configuration=production --stats-json` passes the option to the Angular builder. The browser stats file can be opened in the esbuild analyzer to see how modules contribute to individual chunks of the application. `source-map-explorer` analyzes JavaScript files with source maps and is useful when bytes need to be attributed to sources based on the maps. [Angular CLI](https://angular.dev/cli/build#application-builder-options) · [esbuild analyzer](https://esbuild.github.io/analyze/) · [source-map-explorer](https://github.com/danvk/source-map-explorer)
- **web-vitals.** The standard module exposes LCP, INP and CLS. The diagnostics load the module on demand and record metrics once per document. INP requires an interaction. Some values may appear only after the tab is hidden. The result of one session is for diagnostics; the Core Web Vitals assessment is based on the 75th percentile of user measurements, split separately into mobile and desktop. [web-vitals API](https://github.com/GoogleChrome/web-vitals#usage) · [Core Web Vitals](https://web.dev/articles/vitals)

## Use in the repository

Run the commands in `frontend/`.

| Purpose           | Command and result                                                                                                                                                                                                                                                  |
| ----------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Property tests    | `npx nx test photo-drop-util-upload` runs the examples and `test.prop` from `@fast-check/vitest`. When reproducing a failure, use `seed` and `path` from the fast-check output.                                                                                                 |
| Code documentation | `npm run docs` generates `dist/compodoc/index.html` from the application and libraries.                                                                                                                                                                                        |
| Bundle composition | `npm run perf:bundle` builds the production variant and generates `dist/apps/web/bundle.html`. For a text readout run `npm run perf:stats`, then `node .claude/skills/performance/bundle-report.mjs [package]`.                                                 |
| API contracts     | `npm run api:spec` and `npm run api:generate` create types and Zod Mini schemas from the backend OpenAPI in `libs/shared/util-api-contracts`. The e2e mocks are typed with the contracts, and `npm run check` also checks the `web-e2e` types. Rules: [API-CONTRACTS.md](API-CONTRACTS.md). |
| Web Vitals        | Open a page with `?web-vitals` and check the `[web-vitals]` messages in the console. Click an element on the page and switch the tab to read the metrics reported after an interaction or hiding. The diagnostics write values only to the console and send nothing.        |

The frontend uses `startOfToday()` for limits in local date fields and `addHours()` for blocks lasting 24, 168 or 720 hours. A block has a fixed duration across a time change. Date presentation in templates is handled by Angular DatePipe. The current forms do not accept phone numbers. Introducing such a field is the condition for adding libphonenumber-js.

`npm run check` covers the property tests through the existing Vitest target. When changing the documentation configuration, run `npm run docs`. When the bundle size or performance changes, compare production measurements before and after the change. Reports are written to the ignored `dist/` directory.

## Next steps

Lighthouse removed from the project (user's decision, 2026-12-08).

## Accessibility, integrations and component catalog

- `npm run test:a11y` runs axe in Playwright on the sign-in page, in the 2FA setup dialog and in three states of the public photo collection, on desktop and phone. The JSON results are test attachments. The scenarios also run in the full e2e suite. [Playwright documentation](https://playwright.dev/docs/accessibility-testing)
- The `AccountApi` integration test uses MSW in Node to intercept real requests of the HTTP client. Reset the handlers after each test and report requests without a handler. Playwright keeps its own request interception. [MSW integration](https://mswjs.io/guides/integrations/node)
- `npm run storybook` runs the catalog on port 6006. `npm run storybook:build` writes the static version to `dist/storybook/`. The first stories show the date field in PL/EN, a dialog and a list while loading. The switch in the toolbar changes the theme. [Storybook for Angular with Vite](https://storybook.js.org/docs/get-started/frameworks/angular-vite)
- The full frontend audit (commands in order and manual tests) is described by the `frontend-audit` skill.
