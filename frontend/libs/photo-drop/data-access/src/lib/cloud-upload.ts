import { inject, Service } from '@angular/core';
import { contentRange, offsetFromRange } from '@fr-tech/photo-drop/util-upload';
import { API_BASE_URL, apiUrl } from '@fr-tech/shared/util-config';

import { xhrPut } from './xhr-put';

/** Answer of the cloud to one chunk (Google resumable protocol, also the dev fake). */
export interface CloudChunkResult {
  /** HTTP status; 0 = no connection (or blocked by the network / an extension). */
  status: number;
  /** Bytes the cloud has after this request. */
  received: number;
}

/** Bytes the cloud has after an answer: 308 + `Range`, 2xx = all up to `end`. */
function receivedFrom(
  status: number,
  range: string | null,
  end: number,
): number {
  if (status === 308) return offsetFromRange(range);
  return status >= 200 && status < 300 ? end : 0;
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

  /**
   * One chunk. `onProgress` gets the bytes of this chunk that left the device
   * (XMLHttpRequest upload events), so the list shows real progress.
   */
  async put(
    url: string,
    headers: Record<string, string>,
    chunk: Blob,
    start: number,
    total: number,
    onProgress?: (loaded: number) => void,
  ): Promise<CloudChunkResult> {
    const end = start + chunk.size;
    const answer = await xhrPut(this.resolve(url), chunk, {
      withCredentials: false,
      headers: { ...headers, 'Content-Range': contentRange(start, end, total) },
      onProgress,
    });
    if (answer.status === 0) return { status: 0, received: start };
    return {
      status: answer.status,
      received: receivedFrom(answer.status, answer.header('Range'), end),
    };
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
        received: receivedFrom(
          response.status,
          response.headers.get('Range'),
          total,
        ),
      };
    } catch {
      return { status: 0, received: 0 };
    }
  }
}
