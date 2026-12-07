import {
  checkFile,
  contentRange,
  formatBytes,
  offsetFromRange,
  retryDelay,
} from './upload-math';

describe('upload math', () => {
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

  it('formats sizes', () => {
    expect(formatBytes(512, 'pl')).toBe('512 B');
    expect(formatBytes(1536 * 1024, 'en')).toBe('1.5 MB');
  });
});
