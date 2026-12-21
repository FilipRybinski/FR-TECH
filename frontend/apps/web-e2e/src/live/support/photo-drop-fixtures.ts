import { type Page, type Route } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import {
  EVENT_ID,
  GUEST_CODE,
  mockPhotoDrop,
} from '../../support/photo-drop-mock';
import { type Lang } from './env';

/*
 * PhotoDrop fixtures for the visual acceptance. The local stack talks to the real Google (useFake=false), so no
 * collection with photos can be made through the API. The real web bundle and the real session are used; only the
 * PhotoDrop API answers come from fixtures (the same contract as the e2e mock, richer data, real PNG pictures).
 */

export { EVENT_ID };

const crcTable = Array.from({ length: 256 }, (_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c >>> 0;
});
const crc32 = (buf: Buffer): number => {
  let c = 0xffffffff;
  for (const b of buf) c = crcTable[(c ^ b) & 0xff] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
};
const chunk = (type: string, data: Buffer): Buffer => {
  const len = Buffer.alloc(4);
  len.writeUInt32BE(data.length);
  const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(crc32(body));
  return Buffer.concat([len, body, crc]);
};

/** A 320x240 RGB gradient PNG whose colors depend on `seed`. */
function pngImage(seed: number): Buffer {
  const w = 320;
  const h = 240;
  const raw = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) {
    const row = y * (w * 3 + 1);
    for (let x = 0; x < w; x++) {
      raw[row + 1 + x * 3] = (x * 0.6 + seed * 40) % 256;
      raw[row + 2 + x * 3] = (y * 200) / h + seed * 8;
      raw[row + 3 + x * 3] = (100 + seed * 25 + (x + y) / 6) % 256;
    }
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(w, 0);
  ihdr.writeUInt32BE(h, 4);
  ihdr[8] = 8;
  ihdr[9] = 2;
  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', ihdr),
    chunk('IDAT', zlib.deflateSync(raw)),
    chunk('IEND', Buffer.alloc(0)),
  ]);
}

const PHOTOS: readonly [string, string, string][] = [
  ['Pomost o zmierzchu.jpg', 'Kasia', '14:42'],
  ['Jesienne brzozy.jpg', 'Marek', '14:31'],
  ['Herbata na tarasie.jpg', 'Ola', '14:12'],
  ['Żaglówka we mgle.jpg', 'Kasia', '13:46'],
  ['Wieczorne światła.jpg', 'Marek', '13:23'],
  ['Jezioro i góry.jpg', 'Ola', '12:58'],
];

const uploadId = (n: number) =>
  `5e1d0c1e-0000-4000-8000-0000000b${String(n).padStart(4, '0')}`;

const json = (route: Route, status: number, body: unknown) =>
  route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });

const FOLDER = {
  id: 'f-1',
  name: 'Weekend nad jeziorem',
  webUrl: 'https://drive.google.com/drive/folders/f-1',
};

function eventDto(status: 'active' | 'closed', photos: number) {
  const NOW = '2026-10-17T10:00:00Z';
  return {
    id: EVENT_ID,
    name: 'Weekend nad jeziorem',
    eventDate: '2026-10-17',
    organizerLabel: 'Ania i Tomek',
    greeting: 'Wrzućcie swoje zdjęcia z weekendu.',
    hasCover: status === 'active',
    status,
    closesAt: null,
    closedAt: status === 'closed' ? NOW : null,
    archivedAt: null,
    code: GUEST_CODE,
    guestUrl: `http://localhost:8080/e/${GUEST_CODE}`,
    storage: {
      provider: 'google',
      accountEmail: 'ala@gmail.com',
      status: status === 'active' ? 'active' : 'ended',
      error: null,
      folder: FOLDER,
      lastTestAt: NOW,
      lastTestOk: true,
      lowSpace: false,
      previousFolder: null,
      endsAt: null,
    },
    rules: {
      closesAt: null,
      guestNameMode: 'optional',
      perDeviceLimit: 50,
      allowVideos: false,
      requiresPin: true,
      notifyOwner: true,
    },
    endReminder: {
      enabled: false,
      status: 'off',
      scheduledFor: null,
      sentAt: null,
    },
    stats: { photos, guests: 3, bytes: photos * 2_400_000, lastUploadAt: NOW },
    createdAt: NOW,
  };
}

const listItem = (
  n: number,
  name: string,
  status: 'active' | 'closed' | 'archived',
  photos: number,
  cover: boolean,
) => ({
  id:
    n === 0
      ? EVENT_ID
      : `5e1d0c1e-0000-4000-8000-00000000f${String(n).padStart(3, '0')}`,
  name,
  eventDate: '2026-10-17',
  status,
  storageStatus: status === 'active' ? 'active' : 'ended',
  provider: 'google',
  closesAt: null,
  closedAt: status === 'active' ? null : '2026-10-18T10:00:00Z',
  photos,
  guests: 3,
  code: n === 0 ? GUEST_CODE : `CODE${n}`,
  guestUrl: `http://localhost:8080/e/CODE${n}`,
  hasCover: cover,
});

const LIST = [
  listItem(0, 'Weekend nad jeziorem', 'active', 6, true),
  listItem(1, 'Urodziny Oli', 'active', 0, false),
  listItem(2, 'Wesele Ani i Tomka', 'closed', 128, false),
  listItem(
    3,
    'Półkolonie letnie 2025 w Bieszczadach z bardzo długą nazwą wydarzenia',
    'archived',
    41,
    false,
  ),
];

export type OwnerScene =
  | 'events'
  | 'gallery'
  | 'loading'
  | 'error'
  | 'empty'
  | 'closed'
  | 'denied'
  | 'share';

/** Installs fixtures for one owner page (call before `goto`). */
export async function mockOwner(page: Page, scene: OwnerScene): Promise<void> {
  const closed = scene === 'closed';
  await mockPhotoDrop(page, {
    withEvent: !closed && scene !== 'denied',
    closed,
    denied: scene === 'denied',
    uploads: 0,
  });
  await page.route(/\/PhotoDrop\/events(\?.*)?$/, (route) => {
    if (route.request().method() !== 'GET') return route.fallback();
    const query = new URL(route.request().url()).searchParams;
    const status = query.get('status') ?? 'all';
    const q = (query.get('q') ?? '').toLowerCase();
    const items = LIST.filter(
      (i) =>
        (status === 'all' ||
          (status === 'ended' ? i.status !== 'active' : i.status === status)) &&
        i.name.toLowerCase().includes(q),
    );
    return json(route, 200, {
      items,
      nextCursor: null,
      counts: { active: 2, closed: 1, archived: 1 },
    });
  });
  await page.route(new RegExp(`/PhotoDrop/events/${EVENT_ID}$`), (route) => {
    if (scene === 'denied')
      return json(route, 403, { code: 'FORBIDDEN', reason: '' });
    return json(
      route,
      200,
      eventDto(closed ? 'closed' : 'active', scene === 'empty' ? 0 : 6),
    );
  });
  await page.route(
    new RegExp(`/PhotoDrop/events/${EVENT_ID}/uploads([?].*)?$`),
    (route) => {
      if (scene === 'loading') return new Promise<void>(() => undefined);
      if (scene === 'error' || scene === 'denied')
        return json(route, scene === 'error' ? 500 : 403, {
          code: scene === 'error' ? 'UNEXPECTED' : 'FORBIDDEN',
          reason: '',
        });
      const photos = scene === 'empty' || closed ? [] : PHOTOS;
      return json(route, 200, {
        items: photos.map(([fileName, guestName, time], i) => ({
          id: uploadId(i + 1),
          guestName,
          mimeType: 'image/jpeg',
          bytes: 2_400_000,
          status: 'done',
          createdAt: `2026-10-17T${time}:00Z`,
          driveWebViewLink: null,
          fileName,
          completedAt: `2026-10-17T${time}:00Z`,
        })),
        nextCursor: null,
      });
    },
  );
  await page.route(
    new RegExp(
      `/PhotoDrop/events/${EVENT_ID}/uploads/[^/]+/(thumbnail|preview)$`,
    ),
    (route) => {
      const n = Number(/b(\d{4})\//.exec(route.request().url())?.[1] ?? 1);
      return route.fulfill({
        status: 200,
        contentType: 'image/png',
        body: pngImage(n),
      });
    },
  );
  await page.route('**/PhotoDrop/e/*/cover**', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'image/png',
      body: pngImage(9),
    }),
  );
}

export interface GuestOptions {
  pin?: boolean;
  closed?: boolean;
}

/** Installs fixtures for the anonymous guest page of the fixture event. */
export async function mockGuest(
  page: Page,
  options: GuestOptions = {},
): Promise<void> {
  await mockPhotoDrop(page, {
    withEvent: true,
    closed: options.closed,
    pin: options.pin ? '482610' : undefined,
  });
  await page.route(`**/PhotoDrop/e/${GUEST_CODE}`, (route) => {
    if (options.closed)
      return json(route, 410, {
        code: 'EVENT_CLOSED',
        reason: 'Zbiórka zakończona.',
        eventName: 'Weekend nad jeziorem',
      });
    return json(route, 200, {
      name: 'Weekend nad jeziorem',
      eventDate: '2026-10-17',
      organizerLabel: 'Ania i Tomek',
      greeting: 'Wrzućcie swoje zdjęcia z weekendu.',
      hasCover: true,
      guestNameMode: 'optional',
      requiresPin: options.pin === true,
      limits: {
        perDevice: 50,
        maxPhotoBytes: 25 * 1024 * 1024,
        maxVideoBytes: null,
        accept: ['image/jpeg', 'image/png', 'image/heic', 'image/webp'],
      },
      closesAt: null,
    });
  });
  await page.route('**/PhotoDrop/e/*/cover**', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'image/png',
      body: pngImage(9),
    }),
  );
}

/** Three small photo files for the guest queue (names like the mockup). */
export function guestFiles(dir: string): string[] {
  fs.mkdirSync(dir, { recursive: true });
  return ['IMG_2041.jpg', 'IMG_2042.jpg', 'IMG_2043.jpg'].map((name, i) => {
    const file = path.join(dir, name);
    fs.writeFileSync(file, pngImage(i + 1));
    return file;
  });
}

export const FAKE_SESSION = '/PhotoDrop/dev/fake-storage/session-1';

/** i18n label of the owner or guest library (`photoDrop.wizard.event.next` etc.). */
export function label(
  lang: Lang,
  key: string,
  scope: 'owner' | 'guest' = 'owner',
): string {
  const dir = scope === 'owner' ? 'feature-owner' : 'feature-guest';
  const file = path.resolve(`libs/photo-drop/${dir}/src/i18n/${lang}.json`);
  let node: unknown = JSON.parse(fs.readFileSync(file, 'utf8'));
  for (const part of key.split('.')) {
    node = (node as Record<string, unknown>)[part];
  }
  if (typeof node !== 'string') throw new Error(`no label ${key}`);
  return node;
}
