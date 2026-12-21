import { HttpErrorResponse } from '@angular/common/http';
import {
  UploadError,
  type UploadSession,
} from '@fr-tech/photo-drop/util-upload';

import { cloudFailure, guestTransport, serverFailure } from './guest-transport';

const httpError = (status: number, code?: string) =>
  new HttpErrorResponse({
    status,
    error: code ? { code, reason: code } : null,
  });

const direct: UploadSession = {
  uploadId: 'u1',
  mode: 'direct',
  uploadUrl: 'https://cloud.example/session/abc',
  headers: { 'X-Upload-Content-Type': 'image/jpeg' },
  chunkSize: 8,
};
const proxy: UploadSession = {
  ...direct,
  mode: 'proxy',
  uploadUrl: null,
  headers: {},
};

function setup() {
  const api = {
    start: vi.fn(async () => ({
      uploadId: 'u1',
      mode: 'direct' as const,
      uploadUrl: '/x',
      method: 'PUT',
      headers: null,
      chunkSize: 8,
    })),
    chunk: vi.fn(
      async (_c: string, _u: string, _d: string, offset: number, bytes: Blob) =>
        offset + bytes.size,
    ),
    progress: vi.fn(async () => 4),
    complete: vi.fn(async () => ({ uploadedCount: 1, remaining: null })),
    abort: vi.fn(async () => undefined),
  };
  const cloud = {
    put: vi.fn(
      async (
        _u: string,
        _h: Record<string, string>,
        chunk: Blob,
        start: number,
      ) => ({ status: 308, received: start + chunk.size }),
    ),
    query: vi.fn(async () => ({ status: 308, received: 3 })),
  };
  const eventError = vi.fn();
  const transport = guestTransport({
    code: 'ABC',
    deviceId: 'd1',
    api,
    cloud,
    pinToken: () => 'pin',
    eventError,
  });
  return { api, cloud, eventError, transport };
}

describe('serverFailure', () => {
  it('retries on no connection, 5xx and 429', () => {
    expect(serverFailure(httpError(0))).toEqual({ kind: 'retry' });
    expect(serverFailure(httpError(502))).toEqual({ kind: 'retry' });
    expect(serverFailure(httpError(429, 'TOO_MANY_ATTEMPTS'))).toEqual({
      kind: 'retry',
    });
  });

  it('starts a new session when the upload is unknown', () => {
    expect(serverFailure(httpError(404, 'UPLOAD_NOT_FOUND'))).toEqual({
      kind: 'session',
    });
  });

  it('ends the file for a folder change and a PIN that was changed', () => {
    expect(serverFailure(httpError(409, 'STORAGE_CHANGED'))).toEqual({
      kind: 'fatal',
      code: 'STORAGE_CHANGED',
    });
    expect(serverFailure(httpError(403, 'PIN_REQUIRED'))).toEqual({
      kind: 'fatal',
      code: 'PIN_REQUIRED',
    });
  });

  it('ends the file with the backend code', () => {
    expect(serverFailure(httpError(403, 'DEVICE_LIMIT_REACHED'))).toEqual({
      kind: 'fatal',
      code: 'DEVICE_LIMIT_REACHED',
    });
    expect(serverFailure(httpError(400))).toEqual({
      kind: 'fatal',
      code: 'unknown',
    });
  });
});

describe('cloudFailure', () => {
  it('accepts 308 and 2xx', () => {
    expect(cloudFailure({ status: 308, received: 1 })).toBeNull();
    expect(cloudFailure({ status: 200, received: 1 })).toBeNull();
  });

  it('retries when offline, restarts an expired session', () => {
    expect(cloudFailure({ status: 0, received: 0 })).toEqual({ kind: 'retry' });
    expect(cloudFailure({ status: 404, received: 0 })).toEqual({
      kind: 'session',
    });
    expect(cloudFailure({ status: 403, received: 0 })).toEqual({
      kind: 'fatal',
      code: 'UPLOAD_REJECTED',
    });
  });
});

describe('guestTransport', () => {
  it('starts with the device, name and PIN token, and maps missing headers', async () => {
    const { api, transport } = setup();
    const session = await transport.start(
      { name: 'a.jpg', type: 'image/jpeg', size: 10 },
      'Kasia',
    );
    expect(api.start).toHaveBeenCalledWith('ABC', {
      fileName: 'a.jpg',
      mimeType: 'image/jpeg',
      size: 10,
      deviceId: 'd1',
      guestName: 'Kasia',
      pinToken: 'pin',
    });
    expect(session.headers).toEqual({});
  });

  it('sends direct chunks to the cloud and proxy chunks through the server', async () => {
    const { api, cloud, transport } = setup();
    expect(await transport.put(direct, new Blob(['abcd']), 0, 4, 10)).toBe(4);
    expect(cloud.put).toHaveBeenCalledWith(
      direct.uploadUrl,
      direct.headers,
      expect.any(Blob),
      0,
      10,
      undefined,
    );
    expect(await transport.put(proxy, new Blob(['abcd']), 4, 8, 10)).toBe(8);
    expect(api.chunk).toHaveBeenCalledWith(
      'ABC',
      'u1',
      'd1',
      4,
      expect.any(Blob),
      undefined,
    );
  });

  it('passes live chunk progress to the cloud and the server', async () => {
    const { api, cloud, transport } = setup();
    const onProgress = vi.fn();
    await transport.put(direct, new Blob(['ab']), 0, 2, 10, onProgress);
    expect(cloud.put).toHaveBeenLastCalledWith(
      direct.uploadUrl,
      direct.headers,
      expect.any(Blob),
      0,
      10,
      onProgress,
    );
    await transport.put(proxy, new Blob(['ab']), 2, 4, 10, onProgress);
    expect(api.chunk).toHaveBeenLastCalledWith(
      'ABC',
      'u1',
      'd1',
      2,
      expect.any(Blob),
      onProgress,
    );
  });

  it('asks the cloud or the server how much it has', async () => {
    const { transport } = setup();
    expect(await transport.query(direct, 10)).toBe(3);
    expect(await transport.query(proxy, 10)).toBe(4);
  });

  it('throws an UploadError the queue understands', async () => {
    const { cloud, transport } = setup();
    cloud.put.mockResolvedValueOnce({ status: 0, received: 0 });
    await expect(
      transport.put(direct, new Blob(['a']), 0, 1, 1),
    ).rejects.toBeInstanceOf(UploadError);
  });

  it('tells the page when the event closed while sending', async () => {
    const { api, eventError, transport } = setup();
    api.complete.mockRejectedValueOnce(httpError(410, 'EVENT_CLOSED'));
    await expect(transport.complete(direct)).rejects.toEqual(
      new UploadError({ kind: 'fatal', code: 'EVENT_CLOSED' }),
    );
    expect(eventError).toHaveBeenCalledWith('EVENT_CLOSED');
  });

  it('tells the page when the PIN was changed, so it asks for the new one', async () => {
    const { api, eventError, transport } = setup();
    api.complete.mockRejectedValueOnce(httpError(403, 'PIN_REQUIRED'));
    await expect(transport.complete(direct)).rejects.toBeInstanceOf(
      UploadError,
    );
    expect(eventError).toHaveBeenCalledWith('PIN_REQUIRED');
  });
});
