import { describe, expect, it } from 'vitest';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

import { galleryEvent } from '../detail/gallery/gallery-fixtures';
import { eventFormFrom } from '../event-form/event-form-model';
import { diffEvent, hasHeavy, initialPinMode, type PinMode } from './edit-diff';

const event: PhotoEventDto = galleryEvent({
  name: 'Wesele',
  eventDate: '2026-12-13',
  organizerLabel: 'Ania',
  greeting: 'Hej',
  hasCover: true,
  closesAt: '2027-01-10T20:00:00Z',
  rules: {
    closesAt: '2027-01-10T20:00:00Z',
    guestNameMode: 'optional',
    perDeviceLimit: 100,
    allowVideos: true,
    requiresPin: true,
    notifyOwner: true,
  },
});

function run(
  patch: Partial<ReturnType<typeof eventFormFrom>> = {},
  pinMode: PinMode = initialPinMode(event),
  cover = { newCover: false, removeCover: false },
) {
  return diffEvent({
    event,
    model: { ...eventFormFrom(event), ...patch },
    pinMode,
    ...cover,
  });
}

describe('diffEvent', () => {
  it('finds nothing in an untouched form', () => {
    expect(run()).toEqual([]);
  });

  it('treats text edits as light and ignores whitespace-only ones', () => {
    expect(run({ name: '  Wesele  ' })).toEqual([]);
    const changes = run({ name: 'Inne', greeting: '' });
    expect(changes.map((c) => c.field)).toEqual(['name', 'greeting']);
    expect(hasHeavy(changes)).toBe(false);
  });

  it('marks an earlier closing, a lower limit, no videos and a PIN change as heavy', () => {
    expect(hasHeavy(run({ closesAt: '2027-01-05T20:00' }))).toBe(true);
    expect(hasHeavy(run({ limit: 50 }))).toBe(true);
    expect(hasHeavy(run({ allowVideos: false }))).toBe(true);
    expect(hasHeavy(run({}, 'set'))).toBe(true);
    expect(hasHeavy(run({}, 'off'))).toBe(true);
  });

  it('keeps a later closing, a higher limit and videos on as light', () => {
    const changes = run({
      closesAt: '2027-02-01T20:00',
      limit: 200,
      notifyOwner: false,
    });
    expect(changes.map((c) => [c.field, c.effect, c.heavy])).toEqual([
      ['closesAt', 'closesLater', false],
      ['limit', 'limitHigher', false],
      ['notifyOwner', 'notifyOwner', false],
    ]);
  });

  it('treats a limit instead of "no limit" as lower, and a date instead of manual closing as sooner', () => {
    const open = {
      ...event,
      rules: { ...event.rules, perDeviceLimit: null, closesAt: null },
    };
    const changes = diffEvent({
      event: open,
      model: {
        ...eventFormFrom(open),
        limit: 50,
        autoClose: true,
        closesAt: '2027-03-01T20:00',
      },
      pinMode: 'keep',
      newCover: false,
      removeCover: false,
    });
    expect(changes.map((c) => [c.field, c.heavy])).toEqual([
      ['closesAt', true],
      ['limit', true],
    ]);
  });

  it('reports a new or removed cover as a light change', () => {
    expect(
      run({}, 'keep', { newCover: true, removeCover: false })[0],
    ).toMatchObject({
      field: 'cover',
      effect: 'coverNew',
      heavy: false,
    });
    expect(
      run({}, 'keep', { newCover: false, removeCover: true })[0],
    ).toMatchObject({
      effect: 'coverRemoved',
    });
  });

  it('reports turning a PIN on for an event without one', () => {
    const plain = {
      ...event,
      rules: { ...event.rules, requiresPin: false },
    };
    const changes = diffEvent({
      event: plain,
      model: eventFormFrom(plain),
      pinMode: 'require',
      newCover: false,
      removeCover: false,
    });
    expect(changes).toEqual([
      { field: 'pin', was: false, now: true, effect: 'pinOn', heavy: true },
    ]);
    expect(initialPinMode(plain)).toBe('none');
  });
});
