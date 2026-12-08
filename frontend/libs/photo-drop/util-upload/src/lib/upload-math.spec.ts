import { fc, test } from '@fast-check/vitest';

import {
  checkFile,
  contentRange,
  fileType,
  formatBytes,
  offsetFromRange,
  retryDelay,
} from './upload-math';

describe('upload math', () => {
  test.prop({
    start: fc.nat({ max: 1_000_000 }),
    length: fc.integer({ min: 1, max: 1_000_000 }),
    remainder: fc.nat({ max: 1_000_000 }),
  })(
    'encodes an inclusive HTTP range from a half-open chunk',
    ({ start, length, remainder }) => {
      const end = start + length;
      expect(contentRange(start, end, end + remainder)).toBe(
        `bytes ${start}-${end - 1}/${end + remainder}`,
      );
    },
  );

  test.prop({ offset: fc.integer({ min: 1, max: Number.MAX_SAFE_INTEGER }) })(
    'recovers the next resumable offset from the acknowledged byte',
    ({ offset }) => {
      expect(offsetFromRange(`bytes=0-${offset - 1}`)).toBe(offset);
    },
  );

  it('backs off 1, 2, 4, 8, 16 s and then gives up', () => {
    expect([1, 2, 3, 4, 5, 6].map(retryDelay)).toEqual([
      1000,
      2000,
      4000,
      8000,
      16000,
      null,
    ]);
  });

  it('builds Content-Range for a chunk', () => {
    expect(contentRange(0, 8, 20)).toBe('bytes 0-7/20');
    expect(contentRange(16, 20, 20)).toBe('bytes 16-19/20');
  });

  it('reads the next offset from a 308 Range header', () => {
    expect(offsetFromRange('bytes=0-524287')).toBe(524288);
    expect(offsetFromRange(null)).toBe(0);
  });

  it('rejects wrong types and too large files before sending', () => {
    const limits = {
      maxPhotoBytes: 100,
      maxVideoBytes: null,
      accept: ['image/*'],
    };
    expect(checkFile({ type: 'image/jpeg', size: 10 }, limits)).toBeNull();
    expect(checkFile({ type: 'image/heic', size: 101 }, limits)).toBe('size');
    expect(
      checkFile(
        { type: 'video/mp4', size: 1 },
        { ...limits, accept: ['image/*', 'video/*'] },
      ),
    ).toBe('type');
    expect(checkFile({ type: '', size: 1 }, limits)).toBe('type');
    expect(
      checkFile(
        { type: 'video/mp4', size: 150 },
        { maxPhotoBytes: 100, maxVideoBytes: 200, accept: ['video/mp4'] },
      ),
    ).toBeNull();
  });

  it('takes the MIME type from the extension when the picker gave none', () => {
    expect(fileType({ name: 'IMG_1.HEIC', type: '' })).toBe('image/heic');
    expect(fileType({ name: 'film.mov', type: '' })).toBe('video/quicktime');
    expect(fileType({ name: 'a.jpg', type: 'image/png' })).toBe('image/png');
    expect(fileType({ name: 'notes', type: '' })).toBe('');
  });

  it('formats sizes', () => {
    expect(formatBytes(512, 'pl')).toBe('512 B');
    expect(formatBytes(1536 * 1024, 'en')).toBe('1.5 MB');
  });
});
