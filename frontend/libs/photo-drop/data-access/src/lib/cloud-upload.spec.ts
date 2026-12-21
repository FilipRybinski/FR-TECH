import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@fr-tech/shared/util-config';

import { CloudUpload } from './cloud-upload';
import { FakeXhr } from './fake-xhr';

describe('CloudUpload', () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal('fetch', fetchMock);
    vi.stubGlobal('XMLHttpRequest', FakeXhr);
    TestBed.configureTestingModule({
      providers: [{ provide: API_BASE_URL, useValue: '' }],
    });
  });

  afterEach(() => vi.unstubAllGlobals());

  it('sends a chunk without cookies, with Content-Range, reports progress and reads 308 Range', async () => {
    const loaded: number[] = [];
    const pending = TestBed.inject(CloudUpload).put(
      'https://cloud.example/s',
      { 'X-A': '1' },
      new Blob(['abcd']),
      0,
      10,
      (n) => loaded.push(n),
    );
    const xhr = FakeXhr.current();
    expect(xhr).toMatchObject({
      method: 'PUT',
      url: 'https://cloud.example/s',
      withCredentials: false,
      headers: { 'X-A': '1', 'Content-Range': 'bytes 0-3/10' },
    });
    xhr.progress(1);
    xhr.progress(4);
    xhr.respond(308, '', { Range: 'bytes=0-3' });
    expect(await pending).toEqual({ status: 308, received: 4 });
    expect(loaded).toEqual([1, 4]);
  });

  it('counts the whole chunk when the cloud finished the file', async () => {
    const pending = TestBed.inject(CloudUpload).put(
      '/PhotoDrop/dev/fake-storage/x',
      {},
      new Blob(['ab']),
      8,
      10,
    );
    FakeXhr.current().respond(200, '{}');
    expect(await pending).toEqual({ status: 200, received: 10 });
  });

  it('reports no connection as status 0 and keeps the offset', async () => {
    const pending = TestBed.inject(CloudUpload).put(
      'https://cloud.example/s',
      {},
      new Blob(['ab']),
      4,
      10,
    );
    FakeXhr.current().fail();
    expect(await pending).toEqual({ status: 0, received: 4 });
  });

  it('asks how much the cloud has with bytes */total', async () => {
    fetchMock.mockResolvedValue(
      new Response(null, { status: 308, headers: { Range: 'bytes=0-6' } }),
    );
    const result = await TestBed.inject(CloudUpload).query(
      'https://cloud.example/s',
      10,
    );
    expect(result.received).toBe(7);
    expect(fetchMock.mock.calls[0][1]).toMatchObject({
      headers: { 'Content-Range': 'bytes */10' },
    });
  });
});
