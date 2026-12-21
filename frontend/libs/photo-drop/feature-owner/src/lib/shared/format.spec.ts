import {
  formatEventDate,
  formatTime,
  formatWarsaw,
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

  it('formats each instant in Polish time with its own CET/CEST', () => {
    expect(formatWarsaw('2026-12-15T17:00:00Z', 'pl')).toBe(
      '15 grudnia 2026, 18:00 (czas polski, CET)',
    );
    expect(formatWarsaw('2026-07-15T16:00:00Z', 'en')).toBe(
      '15 July 2026, 18:00 (Polish time, CEST)',
    );
    // the clocks change at 01:00 UTC: each side of it has its own abbreviation
    expect(formatWarsaw('2027-03-28T00:30:00Z', 'pl')).toContain('CET)');
    expect(formatWarsaw('2027-03-28T01:30:00Z', 'pl')).toContain('CEST)');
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

  it('formats only the time of an instant', () => {
    const iso = fromLocalInput('2026-12-14T16:42');
    expect(formatTime(iso, 'pl')).toBe('16:42');
    expect(formatTime(null, 'pl')).toBe('');
  });

  it('shortens the guest url', () => {
    expect(shortUrl('https://fr-tech.pl/e/K7M2')).toBe('fr-tech.pl/e/K7M2');
  });
});
