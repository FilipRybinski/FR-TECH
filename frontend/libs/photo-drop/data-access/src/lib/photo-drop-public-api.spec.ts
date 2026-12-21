import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL, apiErrorCode } from '@fr-tech/shared/util-config';

import { FakeXhr } from './fake-xhr';
import { guestErrorDetails, PhotoDropPublicApi } from './photo-drop-public-api';

describe('guestErrorDetails', () => {
  it('reads the event name and PIN attempts from a guest error', () => {
    const error = new HttpErrorResponse({
      status: 401,
      error: {
        code: 'INVALID_PIN',
        reason: 'x',
        attemptsLeft: 3,
        eventName: 'Wesele',
      },
    });
    expect(guestErrorDetails(error)).toEqual({
      attemptsLeft: 3,
      eventName: 'Wesele',
    });
  });

  it('gives nothing for other errors', () => {
    expect(guestErrorDetails(new Error('x'))).toEqual({});
    expect(guestErrorDetails(new HttpErrorResponse({ status: 0 }))).toEqual({});
  });
});

describe('PhotoDropPublicApi.chunk', () => {
  beforeEach(() => {
    vi.stubGlobal('XMLHttpRequest', FakeXhr);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), { provide: API_BASE_URL, useValue: '' }],
    });
  });

  afterEach(() => vi.unstubAllGlobals());

  it('sends a proxy chunk with real progress and reads the received bytes', async () => {
    const loaded: number[] = [];
    const pending = TestBed.inject(PhotoDropPublicApi).chunk(
      'AB CD',
      'u1',
      'd1',
      4,
      new Blob(['abcd']),
      (n) => loaded.push(n),
    );
    const xhr = FakeXhr.current();
    expect(xhr.method).toBe('PUT');
    expect(xhr.url).toBe(
      '/PhotoDrop/e/AB%20CD/uploads/u1/chunks?deviceId=d1&offset=4',
    );
    expect(xhr.headers['Content-Type']).toBe('application/octet-stream');
    xhr.progress(3);
    xhr.respond(200, '{"receivedBytes":8}');
    expect(await pending).toBe(8);
    expect(loaded).toEqual([3]);
  });

  it('throws an HttpErrorResponse with the backend code', async () => {
    const pending = TestBed.inject(PhotoDropPublicApi).chunk(
      'C',
      'u1',
      'd1',
      0,
      new Blob(['a']),
    );
    FakeXhr.current().respond(410, '{"code":"EVENT_CLOSED","reason":"x"}', {
      'Retry-After': '5',
    });
    const error: unknown = await pending.catch((e: unknown) => e);
    expect(error).toBeInstanceOf(HttpErrorResponse);
    expect(apiErrorCode(error)).toBe('EVENT_CLOSED');
  });
});
