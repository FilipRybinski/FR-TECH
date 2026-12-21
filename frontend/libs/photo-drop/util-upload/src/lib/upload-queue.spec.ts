import { memoryQueueStorage } from './queue-storage';
import {
  UploadError,
  type UploadItem,
  UploadQueue,
  type UploadSession,
  type UploadTransport,
} from './upload-queue';

const session = (id: string): UploadSession => ({
  uploadId: id,
  mode: 'direct',
  uploadUrl: `/fake/${id}`,
  headers: {},
  chunkSize: 4,
});

function file(name: string, bytes: number): File {
  return new File([new Uint8Array(bytes)], name, { type: 'image/jpeg' });
}

/** A receiver that keeps bytes per upload and can fail on demand. */
function fakeTransport() {
  const received = new Map<string, number>();
  let n = 0;
  const failures: UploadError[] = [];
  const transport: UploadTransport & {
    failures: UploadError[];
    received: Map<string, number>;
  } = {
    failures,
    received,
    start: vi.fn(async () => session(`u${++n}`)),
    put: vi.fn(async (s, chunk: Blob, start: number) => {
      const failure = failures.shift();
      if (failure) throw failure;
      received.set(s.uploadId, start + chunk.size);
      return start + chunk.size;
    }),
    query: vi.fn(async (s) => received.get(s.uploadId) ?? 0),
    complete: vi.fn(async () => ({ uploadedCount: n, remaining: null })),
    abort: vi.fn(async () => undefined),
  };
  return transport;
}

function setup(transport = fakeTransport(), storage = memoryQueueStorage()) {
  let items: readonly UploadItem[] = [];
  const completed = vi.fn();
  const waits: number[] = [];
  const queue = new UploadQueue({
    transport,
    storage,
    changed: (next) => (items = next),
    completed,
    chunkBytes: 4,
    wait: async (ms) => {
      waits.push(ms);
    },
    preview: () => null,
  });
  return { queue, transport, storage, completed, waits, items: () => items };
}

const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('UploadQueue', () => {
  it('sends a file in chunks, completes it and forgets it on the device', async () => {
    const { queue, transport, storage, completed, items } = setup();
    await queue.add([file('a.jpg', 10)], 'Ala');
    await settle();
    expect(transport.put).toHaveBeenCalledTimes(3);
    expect(transport.start).toHaveBeenCalledWith(
      expect.objectContaining({ name: 'a.jpg' }),
      'Ala',
    );
    expect(items()[0]).toMatchObject({ status: 'done', sent: 10 });
    expect(completed).toHaveBeenCalledWith({
      uploadedCount: 1,
      remaining: null,
    });
    expect(await storage.all()).toEqual([]);
  });

  it('shows the bytes of a running chunk live and drops unconfirmed bytes on an error', async () => {
    const transport = fakeTransport();
    const seen: number[] = [];
    let fail = true;
    transport.put = vi.fn(
      async (
        s: UploadSession,
        chunk: Blob,
        start: number,
        _end: number,
        _total: number,
        onProgress?: (loaded: number) => void,
      ) => {
        onProgress?.(1);
        seen.push(items()[0].sent);
        onProgress?.(3);
        seen.push(items()[0].sent);
        if (fail) {
          fail = false;
          throw new UploadError({ kind: 'retry' });
        }
        transport.received.set(s.uploadId, start + chunk.size);
        return start + chunk.size;
      },
    );
    const { queue, items } = setup(transport);
    transport.query = vi.fn(async () => 0);
    await queue.add([file('a.jpg', 4)], null);
    await settle();
    // Live 1 and 3 of 4 bytes, back to 0 after the error, then again.
    expect(seen).toEqual([1, 3, 1, 3]);
    expect(items()[0]).toMatchObject({ status: 'done', sent: 4 });
  });

  it('sends at most two files at once', async () => {
    const transport = fakeTransport();
    let running = 0;
    let peak = 0;
    const put = transport.put;
    transport.put = vi.fn(
      async (...args: Parameters<UploadTransport['put']>) => {
        running++;
        peak = Math.max(peak, running);
        await settle();
        running--;
        return put(...args);
      },
    );
    const { queue, items } = setup(transport);
    await queue.add([file('a', 4), file('b', 4), file('c', 4)], null);
    for (let i = 0; i < 10; i++) await settle();
    expect(peak).toBe(2);
    expect(items().every((i) => i.status === 'done')).toBe(true);
  });

  it('retries with backoff and resumes from the bytes the receiver has', async () => {
    const { queue, transport, waits, items } = setup();
    transport.failures.push(
      new UploadError({ kind: 'retry' }),
      new UploadError({ kind: 'retry' }),
    );
    await queue.add([file('a.jpg', 8)], null);
    await settle();
    expect(waits).toEqual([1000, 2000]);
    expect(transport.query).toHaveBeenCalled();
    expect(items()[0].status).toBe('done');
  });

  it('gives up after 5 retries and sends again on "Spróbuj ponownie"', async () => {
    const { queue, transport, items } = setup();
    for (let i = 0; i < 6; i++)
      transport.failures.push(new UploadError({ kind: 'retry' }));
    await queue.add([file('a.jpg', 4)], null);
    await settle();
    expect(items()[0]).toMatchObject({ status: 'failed', error: 'NETWORK' });
    queue.retry(items()[0].id);
    await settle();
    expect(items()[0].status).toBe('done');
  });

  it('shows the backend code of a final error', async () => {
    const { queue, transport, items } = setup();
    transport.start = vi.fn(async () => {
      throw new UploadError({ kind: 'fatal', code: 'DEVICE_LIMIT_REACHED' });
    });
    await queue.add([file('a.jpg', 4)], null);
    await settle();
    expect(items()[0]).toMatchObject({
      status: 'failed',
      error: 'DEVICE_LIMIT_REACHED',
    });
  });

  it('keeps the queue when the PIN changes and resumes only those files after the new PIN', async () => {
    const { queue, transport, items } = setup();
    let pinRejected = true;
    const start = transport.start;
    transport.start = vi.fn(async (...args: Parameters<typeof start>) => {
      if (pinRejected)
        throw new UploadError({ kind: 'fatal', code: 'PIN_REQUIRED' });
      return start(...args);
    });
    await queue.add([file('a.jpg', 4), file('b.jpg', 4)], null);
    await settle();
    expect(items().map((i) => i.error)).toEqual([
      'PIN_REQUIRED',
      'PIN_REQUIRED',
    ]);
    pinRejected = false;
    queue.retryWhere('PIN_REQUIRED');
    for (let i = 0; i < 5; i++) await settle();
    expect(items().every((i) => i.status === 'done')).toBe(true);
  });

  it('starts a new upload on "Spróbuj ponownie" after the folder changed', async () => {
    const { queue, transport, items } = setup();
    const start = transport.start;
    let changed = true;
    transport.start = vi.fn(async (...args: Parameters<typeof start>) => {
      if (changed)
        throw new UploadError({ kind: 'fatal', code: 'STORAGE_CHANGED' });
      return start(...args);
    });
    await queue.add([file('a.jpg', 4)], null);
    await settle();
    expect(items()[0]).toMatchObject({
      status: 'failed',
      error: 'STORAGE_CHANGED',
    });
    changed = false;
    queue.retry(items()[0].id);
    await settle();
    expect(items()[0].status).toBe('done');
  });

  it('waits while offline and continues when the network is back', async () => {
    const { queue, transport, items } = setup();
    queue.setOnline(false);
    await queue.add([file('a.jpg', 4)], null);
    await settle();
    expect(transport.start).not.toHaveBeenCalled();
    expect(items()[0].status).toBe('queued');
    queue.setOnline(true);
    await settle();
    expect(items()[0].status).toBe('done');
  });

  it('starts a new session when the old one expired', async () => {
    const { queue, transport, items } = setup();
    transport.failures.push(new UploadError({ kind: 'session' }));
    await queue.add([file('a.jpg', 4)], null);
    await settle();
    expect(transport.start).toHaveBeenCalledTimes(2);
    expect(items()[0].status).toBe('done');
  });

  it('resumes files left from the last visit', async () => {
    const storage = memoryQueueStorage();
    await storage.put({
      id: 'x',
      file: new Blob([new Uint8Array(8)]),
      name: 'old.jpg',
      type: 'image/jpeg',
      size: 8,
      guestName: null,
      session: session('old'),
      sent: 4,
      createdAt: 1,
    });
    const { queue, transport, items } = setup(fakeTransport(), storage);
    await queue.restore();
    await settle();
    expect(transport.start).not.toHaveBeenCalled();
    expect(transport.put).toHaveBeenCalledWith(
      expect.anything(),
      expect.any(Blob),
      4,
      8,
      8,
      expect.any(Function),
    );
    expect(items()[0].status).toBe('done');
  });

  it('removes a failed file from the list and aborts its session', async () => {
    const { queue, transport, items, storage } = setup();
    transport.failures.push(
      new UploadError({ kind: 'fatal', code: 'FILE_TOO_LARGE' }),
    );
    await queue.add([file('a.jpg', 4)], null);
    await settle();
    await queue.remove(items()[0].id);
    expect(items()).toEqual([]);
    expect(transport.abort).toHaveBeenCalled();
    expect(await storage.all()).toEqual([]);
  });
});
