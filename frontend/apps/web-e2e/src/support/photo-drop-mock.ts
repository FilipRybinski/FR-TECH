import type { Page, Route } from '@playwright/test';
import type {
  DeleteUploadsResultDto,
  DeviceStatusDto,
  EndReminderDto,
  EventFullStatsDto,
  GuestEventDto,
  PendingConnectionDto,
  PhotoDropSummaryDto,
  PhotoEventDto,
  UpdatePhotoEventRequest,
  PhotoEventListItemDto,
  PhotoEventPageDto,
  ProviderDto,
  QuotaDto,
  TestResultDto,
  TestStartDto,
  TestStepDto,
  UploadCompletedDto,
  UploadDto,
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
      previousFolder: null,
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
  /** Requests for photo thumbnails and previews so far (a closed or denied event must make none). */
  imageRequests: () => number;
  /** Ids sent to the bulk delete so far. */
  deleted: () => string[];
  /** PINs the guest tried so far. */
  pinAttempts: () => string[];
  /** Bodies of the owner's edits (`PUT events/{id}`) so far. */
  updates: () => unknown[];
}

/** One listed event of the fake owner (the list only, no detail page behind it). */
export interface ListedEvent {
  name: string;
  status: PhotoEventDto['status'];
}

/** A 1x1 PNG answered for every thumbnail and preview. */
const PIXEL = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==',
  'base64',
);

const uploadId = (n: number) =>
  `5e1d0c1e-0000-4000-8000-0000000b${String(n).padStart(4, '0')}`;

function seededUpload(n: number): UploadDto {
  return {
    id: uploadId(n),
    guestName: n % 2 ? 'Kasia' : null,
    mimeType: 'image/jpeg',
    bytes: 1024 * n,
    status: 'done',
    createdAt: NOW,
    driveWebViewLink: null,
    fileName: `IMG_${String(n).padStart(4, '0')}.jpg`,
    completedAt: NOW,
  };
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
    /** The event starts closed (guests are turned away, the gallery is closed). */
    closed?: boolean;
    /** The event starts in the archive (read-only). */
    archived?: boolean;
    /** The owner has no access to the event: its pages answer 403. */
    denied?: boolean;
    /** Photos of the event (done uploads, IMG_0001.jpg ...). */
    uploads?: number;
    /** The bulk delete deletes all but the first id, which fails `storageError`. */
    partialDelete?: boolean;
    /** Events of the list page (replaces the single event in the list). */
    listed?: ListedEvent[];
    /** The guest has to give this PIN; five wrong ones lock for `lockSeconds`. */
    pin?: string;
    /** Retry-After of the PIN lock (seconds), default 600. */
    lockSeconds?: number;
  } = {},
): Promise<PhotoDropMock> {
  let event: PhotoEventDto | null =
    options.withEvent || options.closed || options.archived || options.denied
      ? options.archived
        ? newEvent('Wesele Ani i Tomka', 'archived', NOW)
        : options.closed
          ? newEvent(
              'Wesele Ani i Tomka',
              'closed',
              NOW,
              options.closesAt ?? null,
            )
          : newEvent(
              'Wesele Ani i Tomka',
              'active',
              null,
              options.closesAt ?? null,
            )
      : null;
  let photos = Array.from({ length: options.uploads ?? 0 }, (_, i) =>
    seededUpload(i + 1),
  );
  let images = 0;
  const deleted: string[] = [];
  const pinAttempts: string[] = [];
  const updates: unknown[] = [];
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
    const query = new URL(route.request().url()).searchParams;
    const status = query.get('status') ?? 'all';
    if (options.listed) {
      const phrase = (query.get('q') ?? '').toLowerCase();
      const all = options.listed;
      const items = all
        .map((l, i) => ({ l, i }))
        .filter(
          ({ l }) =>
            (status === 'all' ||
              (status === 'ended'
                ? l.status !== 'active'
                : l.status === status)) &&
            l.name.toLowerCase().includes(phrase),
        )
        .map(({ l, i }) => ({
          ...listItem(newEvent(l.name, l.status)),
          id: `5e1d0c1e-0000-4000-8000-00000000f${String(i).padStart(3, '0')}`,
        }));
      const count = (s: string) => all.filter((l) => l.status === s).length;
      return json(route, 200, {
        items,
        nextCursor: null,
        counts: {
          active: count('active'),
          closed: count('closed'),
          archived: count('archived'),
        },
      } satisfies PhotoEventPageDto);
    }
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
  await page.route(new RegExp(`/PhotoDrop/events/${EVENT_ID}$`), (route) => {
    if (options.denied)
      return json(route, 403, { code: 'FORBIDDEN', reason: '' });
    if (!event)
      return json(route, 404, { code: 'EVENT_NOT_FOUND', reason: '' });
    if (route.request().method() === 'PUT') {
      const body: UpdatePhotoEventRequest = route.request().postDataJSON();
      updates.push(body);
      event = {
        ...event,
        name: body.name,
        eventDate: body.eventDate ?? null,
        organizerLabel: body.organizerLabel ?? null,
        greeting: body.greeting ?? null,
        rules: {
          ...event.rules,
          closesAt: body.rules.closesAt ?? null,
          perDeviceLimit: body.rules.perDeviceLimit ?? null,
          allowVideos: body.rules.allowVideos,
          notifyOwner: body.rules.notifyOwner,
          requiresPin: body.rules.keepPin || !!body.rules.pin,
        },
      };
    }
    return json(route, 200, event);
  });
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
      options.denied
        ? json(route, 403, { code: 'FORBIDDEN', reason: '' })
        : json(route, 200, {
            items: photos,
            nextCursor: null,
          } satisfies UploadPageDto),
  );
  await page.route(
    new RegExp(
      `/PhotoDrop/events/${EVENT_ID}/uploads/[^/]+/(thumbnail|preview)$`,
    ),
    (route) => {
      images += 1;
      return route.fulfill({
        status: 200,
        contentType: 'image/png',
        body: PIXEL,
      });
    },
  );
  await page.route(
    new RegExp(`/PhotoDrop/events/${EVENT_ID}/uploads/delete$`),
    (route) => {
      const body: unknown = route.request().postDataJSON();
      const ids: string[] =
        typeof body === 'object' &&
        body !== null &&
        'ids' in body &&
        Array.isArray(body.ids)
          ? body.ids.map(String)
          : [];
      const failed = options.partialDelete ? ids.slice(0, 1) : [];
      const done = ids.filter((id) => !failed.includes(id));
      deleted.push(...done);
      photos = photos.filter((p) => !done.includes(p.id));
      return json(route, 200, {
        deleted: done,
        failed: failed.map((id) => ({ id, code: 'storageError' as const })),
      } satisfies DeleteUploadsResultDto);
    },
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
      requiresPin: options.pin !== undefined,
      limits: {
        perDevice: 50,
        maxPhotoBytes: 25 * 1024 * 1024,
        maxVideoBytes: null,
        accept: ['image/jpeg', 'image/png', 'image/heic', 'image/webp'],
      },
      closesAt: null,
    } satisfies GuestEventDto);
  });
  let wrongPins = 0;
  await page.route(`**/PhotoDrop/e/${GUEST_CODE}/pin`, (route) => {
    const body: unknown = route.request().postDataJSON();
    const pin =
      typeof body === 'object' &&
      body !== null &&
      'pin' in body &&
      typeof body.pin === 'string'
        ? body.pin
        : '';
    pinAttempts.push(pin);
    if (wrongPins >= 5) {
      return route.fulfill({
        status: 429,
        contentType: 'application/json',
        headers: { 'Retry-After': String(options.lockSeconds ?? 600) },
        body: JSON.stringify({ code: 'TOO_MANY_ATTEMPTS', reason: '' }),
      });
    }
    if (pin !== options.pin) {
      wrongPins += 1;
      return json(route, 403, {
        code: 'INVALID_PIN',
        reason: '',
        attemptsLeft: 5 - wrongPins,
      });
    }
    return json(route, 200, {
      pinToken: 'pin-token',
      expiresAt: '2026-12-31T10:00:00Z',
    });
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

  return {
    received: () => received,
    imageRequests: () => images,
    deleted: () => deleted,
    pinAttempts: () => pinAttempts,
    updates: () => updates,
  };
}
