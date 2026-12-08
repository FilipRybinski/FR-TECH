/** Chunk size of a direct upload (8 MiB, multiple of 256 KiB for Drive). */
export const CHUNK_BYTES = 8 * 1024 * 1024;
/** Files sent at the same time. */
export const PARALLEL_UPLOADS = 2;

const RETRY_DELAYS_MS = [1000, 2000, 4000, 8000, 16000];

/** Wait before retry `attempt` (1-based): 1, 2, 4, 8, 16 s, then null = give up. */
export function retryDelay(attempt: number): number | null {
  return RETRY_DELAYS_MS[attempt - 1] ?? null;
}

/** `Content-Range` of the bytes `[start, end)` of a file of `total` bytes. */
export function contentRange(
  start: number,
  end: number,
  total: number,
): string {
  return total === 0 ? 'bytes */0' : `bytes ${start}-${end - 1}/${total}`;
}

/**
 * Next offset from the `Range` header of a 308 answer (`bytes=0-524287` →
 * 524288). No header = the server has nothing yet.
 */
export function offsetFromRange(range: string | null): number {
  const match = range ? /bytes=0-(\d+)/.exec(range) : null;
  return match ? Number(match[1]) + 1 : 0;
}

const TYPES_BY_EXTENSION: Readonly<Record<string, string>> = {
  jpg: 'image/jpeg',
  jpeg: 'image/jpeg',
  png: 'image/png',
  webp: 'image/webp',
  gif: 'image/gif',
  heic: 'image/heic',
  heif: 'image/heif',
  avif: 'image/avif',
  mp4: 'video/mp4',
  m4v: 'video/mp4',
  mov: 'video/quicktime',
  webm: 'video/webm',
  '3gp': 'video/3gpp',
};

/**
 * MIME type of a picked file. Android pickers and some desktop browsers give
 * an empty type for HEIC/HEIF and MOV: the extension decides then.
 */
export function fileType(file: { name: string; type: string }): string {
  if (file.type) return file.type;
  const extension = /\.([a-z0-9]+)$/i.exec(file.name)?.[1]?.toLowerCase();
  return (extension && TYPES_BY_EXTENSION[extension]) || '';
}

export type FileProblem = 'type' | 'size' | null;

export interface FileLimits {
  maxPhotoBytes: number;
  maxVideoBytes: number | null;
  accept: readonly string[];
}

function accepted(mime: string, accept: readonly string[]): boolean {
  return accept.some((pattern) =>
    pattern.endsWith('/*')
      ? mime.startsWith(pattern.slice(0, -1))
      : mime === pattern,
  );
}

/** Checked in the browser before anything is sent (the server checks again). */
export function checkFile(
  file: { type: string; size: number },
  limits: FileLimits,
): FileProblem {
  const video = file.type.startsWith('video/');
  if (!file.type || !accepted(file.type, limits.accept)) return 'type';
  if (video && limits.maxVideoBytes === null) return 'type';
  const max = video ? (limits.maxVideoBytes ?? 0) : limits.maxPhotoBytes;
  return file.size > max ? 'size' : null;
}

/** "12,4 MB" style size for the file list. */
export function formatBytes(bytes: number, locale: string): string {
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  const digits = unit === 0 || value >= 100 ? 0 : 1;
  return `${value.toLocaleString(locale, { maximumFractionDigits: digits })} ${units[unit]}`;
}
