import { isSafeLink } from './compose-schema';

describe('isSafeLink (backend NotificationLink rule)', () => {
  it.each(['', '  ', '/app/dashboard', 'https://fr-tech.pl/x'])(
    'accepts %j',
    (link) => expect(isSafeLink(link)).toBe(true),
  );

  it.each([
    'http://fr-tech.pl',
    '//evil.example',
    '/\\evil.example',
    'javascript:alert(1)',
    'app/dashboard',
    `/${'a'.repeat(2048)}`,
  ])('refuses %j', (link) => expect(isSafeLink(link)).toBe(false));
});
