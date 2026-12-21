import { cloudUrl } from './cloud-link';

describe('cloudUrl', () => {
  it('accepts https Google Drive links', () => {
    expect(cloudUrl('https://drive.google.com/drive/folders/abc')).toBe(
      'https://drive.google.com/drive/folders/abc',
    );
  });

  it.each([
    null,
    undefined,
    '',
    'not a url',
    'http://drive.google.com/drive/folders/abc',
    'https://drive.google.com.evil.example/x',
    'https://evil.example/https://drive.google.com/x',
    'https://user:pw@drive.google.com/x',
    'https://drive.google.com:444/x',
    'https://docs.google.com/x',
    'javascript:alert(1)',
  ])('rejects %s', (value) => {
    expect(cloudUrl(value)).toBeNull();
  });
});
