import { isValidFolderName } from './folder-name';

describe('isValidFolderName', () => {
  it.each([
    ['Wesele Ani i Tomka', true],
    ['Urodziny 18.05', true],
    ['', false],
    ['a/b', false],
    ['a\\b', false],
    ['Co? Gdzie?', false],
    ['"cytat"', false],
    ['x'.repeat(81), false],
  ])('%s → %s', (name, valid) => {
    expect(isValidFolderName(name)).toBe(valid);
  });
});
