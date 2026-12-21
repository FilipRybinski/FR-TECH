import { describe, expect, it } from 'vitest';

import { galleryEvent } from '../detail/gallery/gallery-fixtures';
import { driveState } from './drive-section';

describe('driveState', () => {
  it('is ok for an active connection', () => {
    expect(driveState(galleryEvent())).toBe('ok');
  });

  it('is lost when the drive reports an error', () => {
    const base = galleryEvent();
    const storage = base.storage && {
      ...base.storage,
      status: 'error' as const,
    };
    expect(driveState(galleryEvent({ storage }))).toBe('lost');
  });

  it('is ended for an ended connection or none at all', () => {
    const base = galleryEvent();
    const storage = base.storage && {
      ...base.storage,
      status: 'ended' as const,
    };
    expect(driveState(galleryEvent({ storage }))).toBe('ended');
    expect(driveState(galleryEvent({ storage: null }))).toBe('ended');
  });
});
