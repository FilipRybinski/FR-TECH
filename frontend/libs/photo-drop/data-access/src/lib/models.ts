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
