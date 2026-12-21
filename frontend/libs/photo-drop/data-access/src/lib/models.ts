/** Validation limits of the backend (Requests.cs). */
export const PHOTO_DROP_LIMITS: Readonly<
  Record<
    | 'name'
    | 'organizerLabel'
    | 'greeting'
    | 'guestName'
    | 'perDeviceMax'
    | 'coverBytes',
    number
  >
> = {
  name: 80,
  organizerLabel: 60,
  greeting: 500,
  guestName: 60,
  perDeviceMax: 10000,
  coverBytes: 5 * 1024 * 1024,
};

/** Status filter of the event list; `ended` = closed + archived (backend `status=ended`). */
const EVENTS_FILTERS = ['all', 'active', 'ended'] as const;
export type EventsFilter = (typeof EVENTS_FILTERS)[number];

/** Reads a `?status=` value; the old `closed` and `archived` map to `ended`, unknown to `all`. */
export function parseEventsFilter(value: unknown): EventsFilter {
  if (value === 'active') return 'active';
  if (value === 'ended' || value === 'closed' || value === 'archived')
    return 'ended';
  return 'all';
}
