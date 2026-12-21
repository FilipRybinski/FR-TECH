/// <reference types='vite/client' />
import { applicationConfig, type Preview } from '@storybook/angular-vite';
import { provideI18n } from '@fr-tech/shared/util-i18n';

import '../apps/web/src/styles.css';

const preview: Preview = {
  decorators: [
    applicationConfig({ providers: [provideI18n()] }),
    (renderStory, context) => {
      document.documentElement.classList.toggle(
        'dark',
        context.globals['theme'] === 'dark',
      );
      return renderStory();
    },
  ],
  globalTypes: {
    theme: {
      description: 'Motyw FR-TECH',
      toolbar: {
        icon: 'paintbrush',
        items: ['light', 'dark'],
        dynamicTitle: true,
      },
    },
  },
  initialGlobals: { theme: 'light' },
};

export default preview;
