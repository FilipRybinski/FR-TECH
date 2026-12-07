import * as z from 'zod/mini';

/*
 * Responses of PhotoDrop (HANDOFF "Zmiany kontraktu" 2026-12-06, records in
 * microservices/PhotoDrop/PhotoDrop.Core/DTO/PhotoDropDtos.cs). Times are UTC
 * ISO strings, event dates `YYYY-MM-DD`.
 */

export const providerKeySchema = z.enum(['google', 'unavailable']);
export const eventStatusSchema = z.enum(['active', 'closed', 'archived']);
const storageStatusSchema = z.enum(['active', 'error', 'ended']);
export const guestNameModeSchema = z.enum(['none', 'optional', 'required']);
const stepStatusSchema = z.enum(['ok', 'warn', 'fail', 'skipped']);
const uploadModeSchema = z.enum(['direct', 'proxy']);

export const providerSchema = z.object({
  key: providerKeySchema,
  name: z.string(),
  enabled: z.boolean(),
  freeQuotaHint: z.string(),
});

export const authorizationUrlSchema = z.object({
  authorizationUrl: z.string(),
});

const folderSchema = z.object({
  id: z.nullable(z.string()),
  name: z.string(),
  webUrl: z.nullable(z.string()),
});

export const ownFolderSchema = z.object({
  id: z.string(),
  name: z.string(),
  createdAt: z.nullable(z.string()),
});

export const quotaSchema = z.object({
  usedBytes: z.number(),
  limitBytes: z.nullable(z.number()),
});

export const testStepSchema = z.object({
  key: z.string(),
  status: stepStatusSchema,
  code: z.nullable(z.string()),
  message: z.string(),
  durationMs: z.number(),
});

export const testResultSchema = z.object({
  ok: z.boolean(),
  testedAt: z.string(),
  steps: z.array(testStepSchema),
});

export const pendingConnectionSchema = z.object({
  id: z.string(),
  provider: providerKeySchema,
  accountEmail: z.string(),
  folder: z.nullable(folderSchema),
  lastTest: z.nullable(testResultSchema),
  expiresAt: z.string(),
});

const browserUploadSchema = z.object({
  mode: uploadModeSchema,
  uploadUrl: z.nullable(z.string()),
  method: z.nullable(z.string()),
  headers: z.record(z.string(), z.string()),
  size: z.number(),
  chunkSize: z.number(),
  proxyPath: z.nullable(z.string()),
});

export const testStartSchema = z.object({
  testId: z.string(),
  steps: z.array(testStepSchema),
  browserUpload: z.nullable(browserUploadSchema),
  result: z.nullable(testResultSchema),
});

const eventStorageSchema = z.object({
  provider: providerKeySchema,
  accountEmail: z.string(),
  status: storageStatusSchema,
  error: z.nullable(z.string()),
  folder: z.object({
    id: z.string(),
    name: z.string(),
    webUrl: z.nullable(z.string()),
  }),
  lastTestAt: z.nullable(z.string()),
  lastTestOk: z.boolean(),
  lowSpace: z.boolean(),
  endsAt: z.nullable(z.string()),
});

const eventRulesSchema = z.object({
  closesAt: z.nullable(z.string()),
  guestNameMode: guestNameModeSchema,
  perDeviceLimit: z.nullable(z.number()),
  allowVideos: z.boolean(),
  requiresPin: z.boolean(),
  notifyOwner: z.boolean(),
});

export const photoEventSchema = z.object({
  id: z.string(),
  name: z.string(),
  eventDate: z.nullable(z.string()),
  organizerLabel: z.nullable(z.string()),
  greeting: z.nullable(z.string()),
  hasCover: z.boolean(),
  status: eventStatusSchema,
  closesAt: z.nullable(z.string()),
  closedAt: z.nullable(z.string()),
  archivedAt: z.nullable(z.string()),
  code: z.string(),
  guestUrl: z.string(),
  storage: z.nullable(eventStorageSchema),
  rules: eventRulesSchema,
  stats: z.object({
    photos: z.number(),
    guests: z.number(),
    bytes: z.number(),
    lastUploadAt: z.nullable(z.string()),
  }),
  createdAt: z.string(),
});

const eventListItemSchema = z.object({
  id: z.string(),
  name: z.string(),
  eventDate: z.nullable(z.string()),
  status: eventStatusSchema,
  storageStatus: z.nullable(storageStatusSchema),
  provider: z.nullable(providerKeySchema),
  closesAt: z.nullable(z.string()),
  closedAt: z.nullable(z.string()),
  photos: z.number(),
  guests: z.number(),
  code: z.string(),
  guestUrl: z.string(),
  hasCover: z.boolean(),
});

export const eventPageSchema = z.object({
  items: z.array(eventListItemSchema),
  nextCursor: z.nullable(z.string()),
  counts: z.object({
    active: z.number(),
    closed: z.number(),
    archived: z.number(),
  }),
});

const uploadSchema = z.object({
  id: z.string(),
  guestName: z.nullable(z.string()),
  mimeType: z.string(),
  bytes: z.number(),
  status: z.string(),
  createdAt: z.string(),
  driveWebViewLink: z.nullable(z.string()),
});

export const uploadPageSchema = z.object({
  items: z.array(uploadSchema),
  nextCursor: z.nullable(z.string()),
});

export const eventStatsSchema = z.object({
  photos: z.number(),
  videos: z.number(),
  guests: z.number(),
  bytes: z.number(),
  lastUploadAt: z.nullable(z.string()),
  topGuests: z.array(
    z.object({ name: z.nullable(z.string()), count: z.number() }),
  ),
});

export const summarySchema = z.object({
  activeEvents: z.number(),
  photosTotal: z.number(),
  photosToday: z.number(),
  events: z.array(
    z.object({
      id: z.string(),
      name: z.string(),
      photos: z.number(),
      closesAt: z.nullable(z.string()),
      status: eventStatusSchema,
    }),
  ),
});

// ---- guest (anonymous)

export const guestEventSchema = z.object({
  name: z.string(),
  eventDate: z.nullable(z.string()),
  organizerLabel: z.nullable(z.string()),
  greeting: z.nullable(z.string()),
  hasCover: z.boolean(),
  guestNameMode: guestNameModeSchema,
  requiresPin: z.boolean(),
  limits: z.object({
    perDevice: z.nullable(z.number()),
    maxPhotoBytes: z.number(),
    maxVideoBytes: z.nullable(z.number()),
    accept: z.array(z.string()),
  }),
  closesAt: z.nullable(z.string()),
});

export const pinTokenSchema = z.object({
  pinToken: z.string(),
  expiresAt: z.string(),
});

export const deviceStatusSchema = z.object({
  uploadedCount: z.number(),
  remaining: z.nullable(z.number()),
});

export const uploadStartSchema = z.object({
  uploadId: z.string(),
  mode: uploadModeSchema,
  uploadUrl: z.nullable(z.string()),
  method: z.nullable(z.string()),
  headers: z.nullable(z.record(z.string(), z.string())),
  chunkSize: z.number(),
});

export const uploadCompletedSchema = z.object({
  status: z.string(),
  uploadedCount: z.number(),
  remaining: z.nullable(z.number()),
});

export const uploadProgressSchema = z.object({ receivedBytes: z.number() });

/** Extra fields of PhotoDrop errors (`{ code, reason, ... }`). */
export const guestErrorDetailsSchema = z.object({
  eventName: z.optional(z.string()),
  attemptsLeft: z.optional(z.number()),
  rejectReason: z.optional(z.string()),
});
