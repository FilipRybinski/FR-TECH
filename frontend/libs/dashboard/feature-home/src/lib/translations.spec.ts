import { translationPaths } from '@fr-tech/shared/util-i18n/testing';

import en from '../i18n/en.json';
import pl from '../i18n/pl.json';

describe('dashboard home translations', () => {
  it('have the same keys in every language', () => {
    expect(translationPaths(en).sort()).toEqual(translationPaths(pl).sort());
  });
});
