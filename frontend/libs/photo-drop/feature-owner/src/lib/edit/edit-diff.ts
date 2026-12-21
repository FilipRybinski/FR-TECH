import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

import { type EventFormModel } from '../event-form/event-form-model';
import { fromLocalInput } from '../shared/format';

/** What the owner does with the PIN (`keep` and `set` only when the event has one). */
export type PinMode = 'keep' | 'set' | 'off' | 'none' | 'require';

type DiffField =
  | 'name'
  | 'eventDate'
  | 'organizerLabel'
  | 'greeting'
  | 'cover'
  | 'closesAt'
  | 'guestNameMode'
  | 'limit'
  | 'allowVideos'
  | 'notifyOwner'
  | 'pin';

export type DiffValue = string | number | boolean | null;

/** One changed field: was/now are raw values, the page formats them. */
export interface Change {
  field: DiffField;
  /** A change with consequences for guests: it is shown in the review before saving. */
  heavy: boolean;
  was: DiffValue;
  now: DiffValue;
  /** Short key of the effect text (`photoDrop.edit.effect.<effect>`). */
  effect: string;
}

export interface DiffInput {
  event: PhotoEventDto;
  model: EventFormModel;
  pinMode: PinMode;
  /** A new cover was chosen. */
  newCover: boolean;
  /** The current cover is to be removed. */
  removeCover: boolean;
}

/** The mode the form starts in for an event. */
export function initialPinMode(event: PhotoEventDto): PinMode {
  return event.rules.requiresPin ? 'keep' : 'none';
}

function sameInstant(a: string | null, b: string | null): boolean {
  if (a === null || b === null) return a === b;
  return new Date(a).getTime() === new Date(b).getTime();
}

/** Closing sooner than before: a date earlier than the old one, or a date instead of manual closing. */
function closesSooner(was: string | null, now: string | null): boolean {
  if (now === null) return false;
  if (was === null) return true;
  return new Date(now).getTime() < new Date(was).getTime();
}

/** Every difference between the saved event and the form, in the order of the form. */
export function diffEvent(input: DiffInput): Change[] {
  const { event, model, pinMode } = input;
  const changes: Change[] = [];
  const add = (
    field: DiffField,
    was: DiffValue,
    now: DiffValue,
    effect: string,
    heavy = false,
  ): void => {
    changes.push({ field, was, now, effect, heavy });
  };

  const name = model.name.trim();
  if (name !== event.name) add('name', event.name, name, 'name');

  if ((model.eventDate || null) !== event.eventDate)
    add('eventDate', event.eventDate, model.eventDate || null, 'eventDate');

  const organizer = model.organizerLabel.trim() || null;
  if (organizer !== event.organizerLabel)
    add('organizerLabel', event.organizerLabel, organizer, 'organizerLabel');

  const greeting = model.greeting.trim() || null;
  if (greeting !== event.greeting)
    add('greeting', event.greeting, greeting, 'greeting');

  if (input.newCover || input.removeCover)
    add(
      'cover',
      event.hasCover,
      input.newCover,
      input.newCover ? 'coverNew' : 'coverRemoved',
    );

  const closesAt = model.autoClose ? fromLocalInput(model.closesAt) : null;
  if (!sameInstant(closesAt, event.rules.closesAt)) {
    const sooner = closesSooner(event.rules.closesAt, closesAt);
    add(
      'closesAt',
      event.rules.closesAt,
      closesAt,
      closesAt === null
        ? 'closesManual'
        : sooner
          ? 'closesSooner'
          : 'closesLater',
      sooner,
    );
  }

  if (model.guestNameMode !== event.rules.guestNameMode)
    add(
      'guestNameMode',
      event.rules.guestNameMode,
      model.guestNameMode,
      'guestNameMode',
    );

  const limit = model.limit > 0 ? model.limit : null;
  if (limit !== event.rules.perDeviceLimit) {
    const lower =
      limit !== null &&
      (event.rules.perDeviceLimit === null ||
        limit < event.rules.perDeviceLimit);
    add(
      'limit',
      event.rules.perDeviceLimit,
      limit,
      lower ? 'limitLower' : 'limitHigher',
      lower,
    );
  }

  if (model.allowVideos !== event.rules.allowVideos)
    add(
      'allowVideos',
      event.rules.allowVideos,
      model.allowVideos,
      model.allowVideos ? 'videosOn' : 'videosOff',
      !model.allowVideos,
    );

  if (model.notifyOwner !== event.rules.notifyOwner)
    add(
      'notifyOwner',
      event.rules.notifyOwner,
      model.notifyOwner,
      'notifyOwner',
    );

  if (pinMode === 'set') add('pin', true, true, 'pinNew', true);
  else if (pinMode === 'off') add('pin', true, false, 'pinOff', true);
  else if (pinMode === 'require') add('pin', false, true, 'pinOn', true);

  return changes;
}

export function hasHeavy(changes: readonly Change[]): boolean {
  return changes.some((c) => c.heavy);
}
