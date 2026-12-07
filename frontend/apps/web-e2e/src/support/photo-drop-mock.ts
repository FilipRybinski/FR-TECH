import type { Page, Route } from '@playwright/test';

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
const PENDING_ID = 'pc-1';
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
].map((key) => ({
  key,
  status: 'ok',
  code: null,
  message: '',
  durationMs: 120,
}));

function newEvent(
  name: string,
  status = 'active',
  closedAt: string | null = null,
) {
  return {
    id: 'ev-1',
    name,
    eventDate: null,
    organizerLabel: 'Ania i Tomek',
    greeting: null,
    hasCover: false,
    status,
    closesAt: null,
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
      closesAt: null,
      guestNameMode: 'optional',
      perDeviceLimit: null,
      allowVideos: false,
      requiresPin: false,
      notifyOwner: true,
    },
    stats: { photos: 0, guests: 0, bytes: 0, lastUploadAt: null },
    createdAt: NOW,
  };
}

type PhotoEventDto = ReturnType<typeof newEvent>;

function listItem(e: PhotoEventDto) {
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
  options: { withEvent?: boolean } = {},
): Promise<PhotoDropMock> {
  let event: PhotoEventDto | null = options.withEvent
    ? newEvent('Wesele Ani i Tomka')
    : null;
  let pendingFolder: typeof folder | null = null;
  let received = 0;

  const pending = () => ({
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
    ]),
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
      }),
  );
  await page.route(
    /\/PhotoDrop\/(pending-connections\/[^/]+|events\/[^/]+\/storage)\/test$/,
    (route) =>
      json(route, 200, {
        testId: 't-1',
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
      }),
  );
  await page.route(/\/PhotoDrop\/.*\/test\/t-1\/complete$/, (route) =>
    json(route, 200, { ok: true, testedAt: NOW, steps: okSteps }),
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
      new URL(route.request().url()).searchParams.get('status') ?? 'active';
    const items = event && event.status === status ? [listItem(event)] : [];
    return json(route, 200, {
      items,
      nextCursor: null,
      counts: {
        active: event?.status === 'active' ? 1 : 0,
        closed: event?.status === 'closed' ? 1 : 0,
        archived: event?.status === 'archived' ? 1 : 0,
      },
    });
  });
  await page.route(/\/PhotoDrop\/events\/ev-1$/, (route) =>
    event
      ? json(route, 200, event)
      : json(route, 404, { code: 'EVENT_NOT_FOUND', reason: '' }),
  );
  await page.route(/\/PhotoDrop\/events\/ev-1\/close$/, (route) => {
    if (event)
      event = {
        ...event,
        status: 'closed',
        closedAt: NOW,
        storage: { ...event.storage, status: 'ended' },
      };
    return json(route, 200, event);
  });
  await page.route(/\/PhotoDrop\/events\/ev-1\/uploads(\?.*)?$/, (route) =>
    json(route, 200, { items: [], nextCursor: null }),
  );
  await page.route(/\/PhotoDrop\/events\/ev-1\/stats$/, (route) =>
    json(route, 200, {
      photos: 0,
      videos: 0,
      guests: 0,
      bytes: 0,
      lastUploadAt: null,
      topGuests: [],
    }),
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
    }),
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
    });
  });
  await page.route(`**/PhotoDrop/e/${GUEST_CODE}/devices/*`, (route) =>
    json(route, 200, { uploadedCount: 0, remaining: 50 }),
  );
  await page.route(`**/PhotoDrop/e/${GUEST_CODE}/uploads`, (route) =>
    json(route, 201, {
      uploadId: 'up-1',
      mode: 'direct',
      uploadUrl: FAKE_SESSION,
      method: 'PUT',
      headers: null,
      chunkSize: 8 * 1024 * 1024,
    }),
  );
  await page.route(`**${FAKE_SESSION}`, async (route) => {
    received += route.request().postDataBuffer()?.length ?? 0;
    return json(route, 200, {});
  });
  await page.route(
    `**/PhotoDrop/e/${GUEST_CODE}/uploads/up-1/complete`,
    (route) =>
      json(route, 200, { status: 'done', uploadedCount: 1, remaining: 49 }),
  );

  return { received: () => received };
}
