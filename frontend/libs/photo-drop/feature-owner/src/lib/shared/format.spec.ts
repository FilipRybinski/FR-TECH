import {
  formatEventDate,
  fromLocalInput,
  qrFileName,
  shortUrl,
  toLocalInput,
} from './format';

describe('format', () => {
  it('formats the event date in Polish', () => {
    expect(formatEventDate('2026-12-12', 'pl')).toBe('sob., 12 grudnia 2026');
    expect(formatEventDate(null, 'pl')).toBeNull();
  });

  it('round-trips datetime-local through UTC', () => {
    const iso = fromLocalInput('2026-12-14T23:59');
    expect(iso).not.toBeNull();
    expect(toLocalInput(iso)).toBe('2026-12-14T23:59');
    expect(fromLocalInput('')).toBeNull();
  });

  it('names the QR file after the event', () => {
    expect(qrFileName('Wesele Ani i Tomka – Łódź', 'png')).toBe(
      'zbiorka-wesele-ani-i-tomka-lodz-qr.png',
    );
  });

  it('shortens the guest url', () => {
    expect(shortUrl('https://fr-tech.pl/e/K7M2')).toBe('fr-tech.pl/e/K7M2');
  });
});
