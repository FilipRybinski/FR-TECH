import { PHOTO_DROP_LIMITS } from '@fr-tech/photo-drop/data-access';
import * as z from 'zod/mini';

import type { PhotoDropKey } from '../photo-drop-keys';
import { fromLocalInput, toLocalInput } from '../shared/format';
import type {
  EventRulesDto,
  PhotoEventDto,
  UpdatePhotoEventRequest,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

const message = (key: PhotoDropKey): string => key;

/** "Limit na osobę" choices (§ 3.3); 0 = no limit. */
export const LIMIT_CHOICES: readonly number[] = [50, 100, 200, 0];
export const NAME_MODES: readonly EventRulesDto['guestNameMode'][] = [
  'optional',
  'required',
  'none',
];

/** Steps 1 and 3 of the wizard, and the edit page. */
export const eventFormSchema = z.object({
  name: z
    .string()
    .check(
      z.trim(),
      z.minLength(1, message('photoDrop.wizard.event.required')),
      z.maxLength(
        PHOTO_DROP_LIMITS.name,
        message('photoDrop.wizard.event.tooLong'),
      ),
    ),
  eventDate: z.string(),
  organizerLabel: z
    .string()
    .check(
      z.maxLength(
        PHOTO_DROP_LIMITS.organizerLabel,
        message('photoDrop.wizard.event.tooLong'),
      ),
    ),
  greeting: z
    .string()
    .check(
      z.maxLength(
        PHOTO_DROP_LIMITS.greeting,
        message('photoDrop.wizard.event.tooLong'),
      ),
    ),
  autoClose: z.boolean(),
  /** `datetime-local`, used only with `autoClose`. */
  closesAt: z.string(),
  guestNameMode: z.enum(['none', 'optional', 'required']),
  limit: z.number(),
  allowVideos: z.boolean(),
  requirePin: z.boolean(),
  /** Empty with `hasPin` = keep the current PIN (edit). */
  pin: z
    .string()
    .check(
      z.regex(/^(\d{4,6})?$/, message('photoDrop.wizard.rules.pinInvalid')),
    ),
  notifyOwner: z.boolean(),
});
export type EventFormModel = z.input<typeof eventFormSchema>;

export function emptyEventForm(): EventFormModel {
  return {
    name: '',
    eventDate: '',
    organizerLabel: '',
    greeting: '',
    autoClose: false,
    closesAt: '',
    guestNameMode: 'optional',
    limit: 50,
    allowVideos: false,
    requirePin: false,
    pin: '',
    notifyOwner: true,
  };
}

export function eventFormFrom(event: PhotoEventDto): EventFormModel {
  return {
    name: event.name,
    eventDate: event.eventDate ?? '',
    organizerLabel: event.organizerLabel ?? '',
    greeting: event.greeting ?? '',
    autoClose: event.rules.closesAt !== null,
    closesAt: toLocalInput(event.rules.closesAt),
    guestNameMode: event.rules.guestNameMode,
    limit: event.rules.perDeviceLimit ?? 0,
    allowVideos: event.rules.allowVideos,
    requirePin: event.rules.requiresPin,
    pin: '',
    notifyOwner: event.rules.notifyOwner,
  };
}

/** Closing date must be in the future (400 `CLOSES_AT_IN_PAST` otherwise). */
export function closesAtInPast(
  model: EventFormModel,
  now = Date.now(),
): boolean {
  const iso = model.autoClose ? fromLocalInput(model.closesAt) : null;
  return iso !== null && new Date(iso).getTime() <= now;
}

/** The request body; `hadPin` = the event already has a PIN (edit). */
export function toRequest(
  model: EventFormModel,
  hadPin: boolean,
): UpdatePhotoEventRequest {
  const pin = model.requirePin ? model.pin.trim() : '';
  return {
    name: model.name.trim(),
    eventDate: model.eventDate || null,
    organizerLabel: model.organizerLabel.trim() || null,
    greeting: model.greeting.trim() || null,
    rules: {
      closesAt: model.autoClose ? fromLocalInput(model.closesAt) : null,
      guestNameMode: model.guestNameMode,
      perDeviceLimit: model.limit > 0 ? model.limit : null,
      allowVideos: model.allowVideos,
      pin: pin || null,
      notifyOwner: model.notifyOwner,
      keepPin: model.requirePin && !pin && hadPin,
    },
  };
}

/** A PIN is required when turned on for an event that has none yet. */
export function pinMissing(model: EventFormModel, hadPin: boolean): boolean {
  return model.requirePin && !model.pin.trim() && !hadPin;
}
