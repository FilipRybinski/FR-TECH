import type {
  PhotoEventDto,
  UploadDto,
  UploadPageDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

/** An event of the owner for the gallery specs. */
export function galleryEvent(
  patch: Partial<PhotoEventDto> = {},
): PhotoEventDto {
  return {
    id: 'e1',
    name: 'Weekend nad jeziorem',
    eventDate: '2026-10-12',
    organizerLabel: null,
    greeting: null,
    hasCover: false,
    status: 'active',
    closesAt: null,
    closedAt: null,
    archivedAt: null,
    code: 'ABC123',
    guestUrl: 'https://example.test/e/ABC123',
    storage: {
      provider: 'google',
      accountEmail: 'owner@example.test',
      status: 'active',
      error: null,
      folder: {
        id: 'f1',
        name: 'Weekend',
        webUrl: 'https://drive.google.com/drive/folders/f1',
      },
      lastTestAt: null,
      lastTestOk: false,
      lowSpace: false,
      previousFolder: null,
      endsAt: null,
    },
    rules: {
      closesAt: null,
      guestNameMode: 'optional',
      perDeviceLimit: null,
      allowVideos: true,
      requiresPin: false,
      notifyOwner: true,
    },
    endReminder: {
      enabled: false,
      status: 'off',
      scheduledFor: null,
      sentAt: null,
    },
    stats: { photos: 3, guests: 2, bytes: 1000, lastUploadAt: null },
    createdAt: '2026-10-01T10:00:00Z',
    ...patch,
  };
}

export function upload(
  id: string,
  fileName: string,
  patch: Partial<UploadDto> = {},
): UploadDto {
  return {
    id,
    guestName: 'Kasia',
    mimeType: 'image/jpeg',
    bytes: 1000,
    status: 'done',
    createdAt: '2026-10-12T14:40:00Z',
    driveWebViewLink: `https://drive.google.com/file/d/${id}/view`,
    fileName,
    completedAt: '2026-10-12T14:42:00Z',
    ...patch,
  };
}

export function uploadPage(
  items: UploadDto[],
  nextCursor: string | null = null,
): UploadPageDto {
  return { items, nextCursor };
}
