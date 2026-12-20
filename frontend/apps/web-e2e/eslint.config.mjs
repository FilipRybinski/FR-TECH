import playwright from 'eslint-plugin-playwright';
import baseConfig from '../../eslint.config.mjs';

const eslintConfig = [
  playwright.configs['flat/recommended'],
  ...baseConfig,
  {
    files: ['**/*.ts', '**/*.js'],
    rules: {
      // Helpers that wrap expect() count as assertions.
      'playwright/expect-expect': [
        'warn',
        { assertFunctionNames: ['expectEnglish'] },
      ],
    },
  },
  {
    // Live harness (real stack, run by hand with LIVE_E2E=1): it drives a mockup page and a mail folder, so it
    // needs type assertions on JSON, networkidle waits and fixed pauses that the mocked suites avoid.
    files: ['src/live/**/*.ts'],
    rules: {
      '@typescript-eslint/consistent-type-assertions': 'off',
      '@typescript-eslint/consistent-type-imports': 'off',
      '@typescript-eslint/no-non-null-assertion': 'off',
      '@typescript-eslint/no-deprecated': 'off',
      'playwright/no-networkidle': 'off',
      'playwright/no-wait-for-timeout': 'off',
    },
  },
];

export default eslintConfig;
