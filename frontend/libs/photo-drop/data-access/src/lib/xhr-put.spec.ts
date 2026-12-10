import { FakeXhr } from './fake-xhr';
import { xhrPut } from './xhr-put';

describe('xhrPut', () => {
  beforeEach(() => vi.stubGlobal('XMLHttpRequest', FakeXhr));
  afterEach(() => vi.unstubAllGlobals());

  it('reports real upload progress and the answer', async () => {
    const loaded: number[] = [];
    const answer = xhrPut('/x', new Blob(['abcdef']), {
      headers: { 'X-A': '1' },
      onProgress: (n) => loaded.push(n),
    });
    const xhr = FakeXhr.current();
    expect(xhr).toMatchObject({
      method: 'PUT',
      url: '/x',
      withCredentials: false,
      headers: { 'X-A': '1' },
    });
    xhr.progress(2);
    xhr.progress(6);
    xhr.respond(200, '{"a":1}', { Range: 'bytes=0-5' });
    const result = await answer;
    expect(loaded).toEqual([2, 6]);
    expect(result.status).toBe(200);
    expect(result.body).toEqual({ a: 1 });
    expect(result.header('Range')).toBe('bytes=0-5');
  });

  it('resolves a network error with status 0', async () => {
    const answer = xhrPut('/x', new Blob(['a']));
    FakeXhr.current().fail();
    expect((await answer).status).toBe(0);
  });
});
