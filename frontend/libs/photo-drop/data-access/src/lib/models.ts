import type * as z from 'zod/mini';

import type {
  eventPageSchema,
  eventStatsSchema,
  eventStatusSchema,
  guestEventSchema,
  guestNameModeSchema,
  ownFolderSchema,
  pendingConnectionSchema,
  photoEventSchema,
  providerKeySchema,
  providerSchema,
  quotaSchema,
  summarySchema,
  testResultSchema,
  testStartSchema,
  testStepSchema,
  uploadPageSchema,
  uploadStartSchema,
} from './schemas';

export type ProviderKey = z.infer<typeof providerKeySchema>;
export type Provider = z.infer<typeof providerSchema>;
export type EventStatus = z.infer<typeof eventStatusSchema>;
export type GuestNameMode = z.infer<typeof guestNameModeSchema>;
export type PendingConnection = z.infer<typeof pendingConnectionSchema>;
export type OwnFolder = z.infer<typeof ownFolderSchema>;
export type Quota = z.infer<typeof quotaSchema>;
export type TestStep = z.infer<typeof testStepSchema>;
export type TestResult = z.infer<typeof testResultSchema>;
export type TestStart = z.infer<typeof testStartSchema>;
export type PhotoEvent = z.infer<typeof photoEventSchema>;
export type EventPage = z.infer<typeof eventPageSchema>;
export type EventListItem = EventPage['items'][number];
export type UploadPage = z.infer<typeof uploadPageSchema>;
export type EventStats = z.infer<typeof eventStatsSchema>;
export type PhotoDropSummary = z.infer<typeof summarySchema>;
export type GuestEvent = z.infer<typeof guestEventSchema>;
export type UploadStart = z.infer<typeof uploadStartSchema>;

/** `EventRulesRequest` (POST/PUT events). */
interface EventRulesRequest {
  closesAt: string | null;
  guestNameMode: GuestNameMode;
  perDeviceLimit: number | null;
  allowVideos: boolean;
  pin: string | null;
  notifyOwner: boolean;
  keepPin: boolean;
}

/** `CreatePhotoEventRequest` / `UpdatePhotoEventRequest` without the connection. */
export interface EventFormRequest {
  name: string;
  eventDate: string | null;
  organizerLabel: string | null;
  greeting: string | null;
  rules: EventRulesRequest;
}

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
