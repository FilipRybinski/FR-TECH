import type { Page, Route } from '@playwright/test';
import type {
  DeviceStatusDto,
  EndReminderDto,
  EventFullStatsDto,
  GuestEventDto,
  PendingConnectionDto,
  PhotoDropSummaryDto,
  PhotoEventDto,
  PhotoEventListItemDto,
  PhotoEventPageDto,
  ProviderDto,
  QuotaDto,
  TestResultDto,
  TestStartDto,
  TestStepDto,
  UploadCompletedDto,
  UploadPageDto,
  UploadStartDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

/*
 * Fake PhotoDrop for e2e (HANDOFF "Zmiany kontraktu" 2026-12-06): the owner
 * API with one cloud connection (fake Google), the connection test with a
 * browser step, events, and the guest API with direct uploads to a fake
 * session URL. State lives per page.
 */

const json = (route: Route, status: number, body: unknown) =>
  route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });

const NOW = '2026-12-07T10:00:00Z';
const PENDING_ID = '5e1d0c1e-0000-4000-8000-0000000000c1';
const TEST_ID = '5e1d0c1e-0000-4000-8000-0000000000e1';
const UPLOAD_ID = '5e1d0c1e-0000-4000-8000-0000000000a1';
/** The one event of the fake owner (its pages: `/app/photo-drop/${EVENT_ID}`). */
export const EVENT_ID = '5e1d0c1e-0000-4000-8000-000000000e01';
const FAKE_SESSION = '/PhotoDrop/dev/fake-storage/session-1';
const FAKE_TEST = '/PhotoDrop/dev/fake-storage/test-1';

export const GUEST_CODE = 'WESELE24';

const folder = {
  id: 'f-1',
  name: 'Wesele Ani i Tomka',
  webUrl: 'https://drive.example/f-1',
};

const okSteps = [
  'oauth',
  'scopes',
  'folder',
  'serverWrite',
  'browserUpload',
  'readBack',
  'cleanup',
].map<TestStepDto>((key) => ({
  key,
  status: 'ok',
  code: null,
  message: '',
  durationMs: 120,
}));

const REMINDER_OFF: EndReminderDto = {
  enabled: false,
  status: 'off',
  scheduledFor: null,
  sentAt: null,
};

function newEvent(
  name: string,
  status: PhotoEventDto['status'] = 'active',
  closedAt: string | null = null,
  closesAt: string | null = null,
): PhotoEventDto {
  return {
    id: EVENT_ID,
    name,
    eventDate: null,
    organizerLabel: 'Ania i Tomek',
    greeting: null,
    hasCover: false,
    status,
    closesAt,
    closedAt,
    archivedAt: null,
    code: GUEST_CODE,
    guestUrl: `http://localhost:4200/e/${GUEST_CODE}`,
    storage: {
      provider: 'google',
      accountEmail: 'ala@gmail.com',
      status: 'active',
      error: null,
      folder,
      lastTestAt: NOW,
      lastTestOk: true,
      lowSpace: false,
      endsAt: null,
    },
    rules: {
      closesAt,
      guestNameMode: 'optional',
      perDeviceLimit: null,
      allowVideos: false,
      requiresPin: false,
      notifyOwner: true,
    },
    endReminder: REMINDER_OFF,
    stats: { photos: 0, guests: 0, bytes: 0, lastUploadAt: null },
    createdAt: NOW,
  };
}

function listItem(e: PhotoEventDto): PhotoEventListItemDto {
  return {
    id: e.id,
    name: e.name,
    eventDate: null,
    status: e.status,
    storageStatus: e.status === 'active' ? 'active' : 'ended',
    provider: 'google',
    closesAt: null,
    closedAt: e.closedAt,
    photos: 0,
    guests: 0,
    code: GUEST_CODE,
    guestUrl: `http://localhost:4200/e/${GUEST_CODE}`,
    hasCover: false,
  };
}

export interface PhotoDropMock {
  /** Bytes the fake cloud received from guests. */
  received: () => number;
}

/** Fakes PhotoDrop for one page; the owner starts with no events, or with one active. */
export async function mockPhotoDrop(
  page: Page,
  options: {
    withEvent?: boolean;
    /** End of the collection (UTC ISO); the reminder switch needs one. */
    closesAt?: string;
    /** The end-reminder PUT answers 409 `END_REMINDER_UNAVAILABLE`. */
    reminderConflict?: boolean;
  } = {},
): Promise<PhotoDropMock> {
  let event: PhotoEventDto | null = options.withEvent
    ? newEvent('Wesele Ani i Tomka', 'active', null, options.closesAt ?? null)
    : null;
  let pendingFolder: typeof folder | null = null;
  let received = 0;

  const pending = (): PendingConnectionDto => ({
    id: PENDING_ID,
    provider: 'google',
    accountEmail: 'ala@gmail.com',
    folder: pendingFolder,
    lastTest: null,
    expiresAt: '2026-12-08T10:00:00Z',
  });

  // ---- owner
  await page.route('**/PhotoDrop/providers', (route) =>
    json(route, 200, [
      {
        key: 'google',
        name: 'Dysk Google',
        enabled: true,
        freeQuotaHint: '15 GB',
      },
    ] satisfies ProviderDto[]),
  );
  await page.route('**/PhotoDrop/connections/*/start', (route) => {
    const body: unknown = route.request().postDataJSON();
    const returnTo =
      typeof body === 'object' &&
      body !== null &&
      'returnTo' in body &&
      typeof body.returnTo === 'string'
        ? body.returnTo
        : '/app/photo-drop/new?step=2';
    // The consent screen of the cloud is skipped: straight back with the connection.
    return json(route, 200, {
      authorizationUrl: `${returnTo}&pendingConnectionId=${PENDING_ID}`,
    });
  });
  await page.route(`**/PhotoDrop/pending-connections/${PENDING_ID}`, (route) =>
    route.request().method() === 'DELETE'
      ? route.fulfill({ status: 204 })
      : json(route, 200, pending()),
  );
  await page.route(
    `**/PhotoDrop/pending-connections/${PENDING_ID}/folders`,
    (route) => json(route, 200, []),
  );
  await page.route(
    `**/PhotoDrop/pending-connections/${PENDING_ID}/folder`,
    (route) => {
      pendingFolder = folder;
      return json(route, 200, pending());
    },
  );
  await page.route(
    `**/PhotoDrop/pending-connections/${PENDING_ID}/quota`,
    (route) =>
      json(route, 200, {
        usedBytes: 2_000_000_000,
        limitBytes: 15_000_000_000,
      } satisfies QuotaDto),
  );
  await page.route(
    /\/PhotoDrop\/(pending-connections\/[^/]+|events\/[^/]+\/storage)\/test$/,
    (route) =>
      json(route, 200, {
        testId: TEST_ID,
        steps: okSteps.map((s) =>
          s.key === 'browserUpload' ||
          s.key === 'readBack' ||
          s.key === 'cleanup'
            ? { ...s, status: 'skipped' }
            : s,
        ),
        browserUpload: {
          mode: 'direct',
          uploadUrl: FAKE_TEST,
          method: 'PUT',
          headers: {},
          size: 4096,
          chunkSize: 4096,
          proxyPath: null,
        },
        result: null,
      } satisfies TestStartDto),
  );
  await page.route(
    new RegExp(`/PhotoDrop/.*/test/${TEST_ID}/complete$`),
    (route) =>
      json(route, 200, {
        ok: true,
        testedAt: NOW,
        steps: okSteps,
      } satisfies TestResultDto),
  );
  await page.route(`**${FAKE_TEST}`, (route) => json(route, 200, {}));

  await page.route(/\/PhotoDrop\/events(\?.*)?$/, (route) => {
    if (route.request().method() === 'POST') {
      const body: unknown = route.request().postDataJSON();
      const name =
        typeof body === 'object' &&
        body !== null &&
        'name' in body &&
        typeof body.name === 'string'
          ? body.name
          : 'Wydarzenie';
      event = newEvent(name);
      return json(route, 201, event);
    }
    const status =
      new URL(route.request().url()).searchParams.get('status') ?? 'all';
    const matches =
      status === 'all' ||
      (status === 'ended'
        ? event?.status !== 'active'
        : event?.status === status);
    const items = event && matches ? [listItem(event)] : [];
    return json(route, 200, {
      items,
      nextCursor: null,
      counts: {
        active: event?.status === 'active' ? 1 : 0,
        closed: event?.status === 'closed' ? 1 : 0,
        archived: event?.status === 'archived' ? 1 : 0,
      },
    } satisfies PhotoEventPageDto);
  });
  await page.route(new RegExp(`/PhotoDrop/events/${EVENT_ID}$`), (route) =>
    event
      ? json(route, 200, event)
      : json(route, 404, { code: 'EVENT_NOT_FOUND', reason: '' }),
  );
  await page.route(
    new RegExp(`/PhotoDrop/events/${EVENT_ID}/close$`),
    (route) => {
      if (event)
        event = {
          ...event,
          status: 'closed',
          closedAt: NOW,
          endReminder: REMINDER_OFF,
          storage: event.storage && { ...event.storage, status: 'ended' },
        };
      return json(route, 200, event);
    },
  );
  await page.route(
    new RegExp(`/PhotoDrop/events/${EVENT_ID}/end-reminder$`),
    (route) => {
      if (!event)
        return json(route, 404, { code: 'EVENT_NOT_FOUND', reason: '' });
      if (options.reminderConflict)
        return json(route, 409, {
          code: 'END_REMINDER_UNAVAILABLE',
          reason: 'Przypomnienie jest niedostępne.',
        });
      const enabled = route.request().postDataJSON().enabled === true;
      const closesAt = event.closesAt;
      event = {
        ...event,
        endReminder:
          enabled && closesAt
            ? {
                enabled: true,
                status: 'scheduled',
                scheduledFor: new Date(
                  Date.parse(closesAt) - 24 * 60 * 60 * 1000,
                ).toISOString(),
                sentAt: null,
              }
            : REMINDER_OFF,
      };
      return json(route, 200, event);
    },
  );
  await page.route(
    new RegExp(`/PhotoDrop/events/${EVENT_ID}/uploads([?].*)?$`),
    (route) =>
      json(route, 200, { items: [], nextCursor: null } satisfies UploadPageDto),
  );
  await page.route(
    new RegExp(`/PhotoDrop/events/${EVENT_ID}/stats$`),
    (route) =>
      json(route, 200, {
        photos: 0,
        videos: 0,
        guests: 0,
        bytes: 0,
        lastUploadAt: null,
        topGuests: [],
      } satisfies EventFullStatsDto),
  );
  await page.route('**/PhotoDrop/summary', (route) =>
    json(route, 200, {
      activeEvents: event?.status === 'active' ? 1 : 0,
      photosTotal: 0,
      photosToday: 0,
      events: event
        ? [
            {
              id: event.id,
              name: event.name,
              photos: 0,
              closesAt: null,
              status: event.status,
            },
          ]
        : [],
    } satisfies PhotoDropSummaryDto),
  );

  // ---- guest
  await page.route(`**/PhotoDrop/e/${GUEST_CODE}`, (route) => {
    if (event && event.status !== 'active') {
      return json(route, 410, {
        code: 'EVENT_CLOSED',
        reason: 'Zbiórka zakończona.',
        eventName: event.name,
      });
    }
    return json(route, 200, {
      name: event?.name ?? 'Wesele Ani i Tomka',
      eventDate: '2026-12-12',
      organizerLabel: 'Ania i Tomek',
      greeting: 'Dziękujemy, że jesteście z nami!',
      hasCover: false,
      guestNameMode: 'optional',
      requiresPin: false,
      limits: {
        perDevice: 50,
        maxPhotoBytes: 25 * 1024 * 1024,
        maxVideoBytes: null,
        accept: ['image/jpeg', 'image/png', 'image/heic', 'image/webp'],
      },
      closesAt: null,
    } satisfies GuestEventDto);
  });
  await page.route(`**/PhotoDrop/e/${GUEST_CODE}/devices/*`, (route) =>
    json(route, 200, {
      uploadedCount: 0,
      remaining: 50,
    } satisfies DeviceStatusDto),
  );
  await page.route(`**/PhotoDrop/e/${GUEST_CODE}/uploads`, (route) =>
    json(route, 201, {
      uploadId: UPLOAD_ID,
      mode: 'direct',
      uploadUrl: FAKE_SESSION,
      method: 'PUT',
      headers: null,
      chunkSize: 8 * 1024 * 1024,
    } satisfies UploadStartDto),
  );
  await page.route(`**${FAKE_SESSION}`, async (route) => {
    received += route.request().postDataBuffer()?.length ?? 0;
    return json(route, 200, {});
  });
  await page.route(
    `**/PhotoDrop/e/${GUEST_CODE}/uploads/${UPLOAD_ID}/complete`,
    (route) =>
      json(route, 200, {
        status: 'done',
        uploadedCount: 1,
        remaining: 49,
      } satisfies UploadCompletedDto),
  );

  return { received: () => received };
}
