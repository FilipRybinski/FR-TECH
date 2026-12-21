import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@fr-tech/shared/util-config';

import { parseEventsFilter } from './models';
import { PhotoDropApi } from './photo-drop-api';

describe('PhotoDropApi', () => {
  let api: PhotoDropApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: '' },
      ],
    });
    api = TestBed.inject(PhotoDropApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('builds image URLs of the owner', () => {
    expect(api.previewUrl('e1', 'u1')).toMatch(
      /PhotoDrop\/events\/e1\/uploads\/u1\/preview$/,
    );
    expect(api.thumbnailUrl('e1', 'u1')).toMatch(/uploads\/u1\/thumbnail$/);
  });

  it('adds the cover version only when given', () => {
    expect(api.coverUrl('AB12')).toMatch(/e\/AB12\/cover$/);
    expect(api.coverUrl('AB12', 3)).toMatch(/e\/AB12\/cover\?v=3$/);
    expect(api.coverUrl('AB12', 'a b')).toMatch(/\?v=a%20b$/);
  });

  it('asks the list with the status filter', async () => {
    const pending = api.events('ended', 'wes', null);
    const req = http.expectOne((r) => r.url.endsWith('/PhotoDrop/events'));
    expect(req.request.params.get('status')).toBe('ended');
    expect(req.request.params.get('q')).toBe('wes');
    req.flush({
      items: [],
      nextCursor: null,
      counts: { active: 0, closed: 0, archived: 0 },
    });
    expect((await pending).items).toEqual([]);
  });

  it('bulk deletes and returns the partial result', async () => {
    const id = '11111111-1111-4111-8111-111111111111';
    const bad = '22222222-2222-4222-8222-222222222222';
    const pending = api.deleteUploads('e1', [id, bad]);
    const req = http.expectOne((r) =>
      r.url.endsWith('/PhotoDrop/events/e1/uploads/delete'),
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ ids: [id, bad] });
    req.flush({ deleted: [id], failed: [{ id: bad, code: 'storageError' }] });
    expect(await pending).toEqual({
      deleted: [id],
      failed: [{ id: bad, code: 'storageError' }],
    });
  });
});

describe('parseEventsFilter', () => {
  it.each([
    ['active', 'active'],
    ['ended', 'ended'],
    ['closed', 'ended'],
    ['archived', 'ended'],
    ['all', 'all'],
    ['x', 'all'],
    [null, 'all'],
  ])('%s -> %s', (value, expected) => {
    expect(parseEventsFilter(value)).toBe(expected);
  });
});
