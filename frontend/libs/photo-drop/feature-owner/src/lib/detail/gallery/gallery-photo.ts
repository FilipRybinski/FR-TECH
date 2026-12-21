import { cloudUrl } from '@fr-tech/photo-drop/data-access';
import type { UploadDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

import { formatTime } from '../../shared/format';

/** One finished upload as the gallery shows it. The name is always plain text. */
export interface GalleryPhoto {
  readonly id: string;
  readonly name: string;
  readonly guest: string | null;
  readonly time: string;
  readonly isVideo: boolean;
  /** `https://drive.google.com/...` or `null` (then no link). */
  readonly cloudUrl: string | null;
}

export function toGalleryPhoto(upload: UploadDto, lang: string): GalleryPhoto {
  return {
    id: upload.id,
    name: upload.fileName,
    guest: upload.guestName,
    time: formatTime(upload.completedAt ?? upload.createdAt, lang),
    isVideo: upload.mimeType.startsWith('video/'),
    cloudUrl: cloudUrl(upload.driveWebViewLink),
  };
}
