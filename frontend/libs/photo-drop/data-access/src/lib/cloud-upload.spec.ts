import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@myapp/shared/util-config';

import { CloudUpload } from './cloud-upload';

describe('CloudUpload', () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal('fetch', fetchMock);
    TestBed.configureTestingModule({
      providers: [{ provide: API_BASE_URL, useValue: '' }],
    });
  });

  afterEach(() => vi.unstubAllGlobals());

  it('sends a chunk without cookies, with Content-Range, and reads 308 Range', async () => {
    fetchMock.mockResolvedValue(
      new Response(null, { status: 308, headers: { Range: 'bytes=0-3' } }),
    );
    const result = await TestBed.inject(CloudUpload).put(
      'https://cloud.example/s',
      { 'X-A': '1' },
      new Blob(['abcd']),
      0,
      10,
    );
    expect(result).toEqual({ status: 308, received: 4 });
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe('https://cloud.example/s');
    expect(init).toMatchObject({
      method: 'PUT',
      credentials: 'omit',
      headers: { 'X-A': '1', 'Content-Range': 'bytes 0-3/10' },
    });
  });

  it('counts the whole chunk when the cloud finished the file', async () => {
    fetchMock.mockResolvedValue(new Response('{}', { status: 200 }));
    const result = await TestBed.inject(CloudUpload).put(
      '/PhotoDrop/dev/fake-storage/x',
      {},
      new Blob(['ab']),
      8,
      10,
    );
    expect(result).toEqual({ status: 200, received: 10 });
  });

  it('reports no connection as status 0 and keeps the offset', async () => {
    fetchMock.mockRejectedValue(new TypeError('Failed to fetch'));
    const result = await TestBed.inject(CloudUpload).put(
      'https://cloud.example/s',
      {},
      new Blob(['ab']),
      4,
      10,
    );
    expect(result).toEqual({ status: 0, received: 4 });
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
