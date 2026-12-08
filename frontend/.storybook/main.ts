import type { StorybookConfig } from '@storybook/angular-vite';
import { mergeConfig } from 'vite';

const config: StorybookConfig = {
  framework: {
    name: '@storybook/angular-vite',
    options: { tsconfig: '.storybook/tsconfig.json', compodoc: false },
  },
  features: { docgenServer: false, componentsManifest: false },
  stories: ['./*.stories.ts'],
  staticDirs: ['../apps/web/public'],
  viteFinal: (config) =>
    mergeConfig(config, { resolve: { tsconfigPaths: true } }),
};

export default config;
