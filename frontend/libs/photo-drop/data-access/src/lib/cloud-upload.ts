import { inject, Service } from '@angular/core';
import { API_BASE_URL, apiUrl } from '@myapp/shared/util-config';

/** Answer of the cloud to one chunk (Google resumable protocol, also the dev fake). */
export interface CloudChunkResult {
  /** HTTP status; 0 = no connection (or blocked by the network / an extension). */
  status: number;
  /** Bytes the cloud has after this request. */
  received: number;
}

function receivedFrom(response: Response, end: number): number {
  if (response.status === 308) {
    const match = /bytes=0-(\d+)/.exec(response.headers.get('Range') ?? '');
    return match ? Number(match[1]) + 1 : 0;
  }
  return response.ok ? end : 0;
}

/**
 * Sends bytes straight from the browser to the cloud session URL given by
 * PhotoDrop (variant A of D1). No cookies, no app headers: the URL itself is
 * the permission, and it is never logged or stored outside this device.
 * Relative URLs (dev fake storage) go through the API base URL.
 */
@Service()
export class CloudUpload {
  private readonly baseUrl = inject(API_BASE_URL);

  private resolve(url: string): string {
    return /^https?:\/\//.test(url) ? url : apiUrl(this.baseUrl, url);
  }

  async put(
    url: string,
    headers: Record<string, string>,
    chunk: Blob,
    start: number,
    total: number,
  ): Promise<CloudChunkResult> {
    const end = start + chunk.size;
    try {
      const response = await fetch(this.resolve(url), {
        method: 'PUT',
        credentials: 'omit',
        headers: {
          ...headers,
          'Content-Range':
            total === 0 ? 'bytes */0' : `bytes ${start}-${end - 1}/${total}`,
        },
        body: chunk,
      });
      return { status: response.status, received: receivedFrom(response, end) };
    } catch {
      return { status: 0, received: start };
    }
  }

  /** How many bytes the cloud already has (`Content-Range: bytes *\/total`). */
  async query(url: string, total: number): Promise<CloudChunkResult> {
    try {
      const response = await fetch(this.resolve(url), {
        method: 'PUT',
        credentials: 'omit',
        headers: { 'Content-Range': `bytes */${total}` },
      });
      return {
        status: response.status,
        received: receivedFrom(response, total),
      };
    } catch {
      return { status: 0, received: 0 };
    }
  }
}
