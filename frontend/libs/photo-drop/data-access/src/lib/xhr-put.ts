/** Answer of {@link xhrPut}: status 0 = no connection (or blocked). */
export interface XhrAnswer {
  status: number;
  /** JSON body when it parses, otherwise the text (or null when empty). */
  body: unknown;
  header(name: string): string | null;
}

export interface XhrPutOptions {
  headers?: Record<string, string>;
  withCredentials?: boolean;
  /** Bytes of `body` handed to the network so far (real progress, not simulated). */
  onProgress?: (loaded: number) => void;
}

function parse(text: string): unknown {
  if (!text) return null;
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

/**
 * PUT with upload progress. Fetch cannot report how many request bytes left
 * the device, so chunks go through XMLHttpRequest (`upload.onprogress`).
 * Never rejects: a network error resolves with status 0.
 */
export function xhrPut(
  url: string,
  body: Blob,
  options: XhrPutOptions = {},
): Promise<XhrAnswer> {
  return new Promise((resolve) => {
    const xhr = new XMLHttpRequest();
    xhr.open('PUT', url);
    xhr.withCredentials = options.withCredentials ?? false;
    for (const [name, value] of Object.entries(options.headers ?? {})) {
      xhr.setRequestHeader(name, value);
    }
    const onProgress = options.onProgress;
    if (onProgress) {
      xhr.upload.addEventListener('progress', (event) => {
        onProgress(Math.min(event.loaded, body.size));
      });
    }
    const failed = () => resolve({ status: 0, body: null, header: () => null });
    xhr.addEventListener('load', () =>
      resolve({
        status: xhr.status,
        body: parse(xhr.responseText),
        header: (name) => xhr.getResponseHeader(name),
      }),
    );
    xhr.addEventListener('error', failed);
    xhr.addEventListener('abort', failed);
    xhr.addEventListener('timeout', failed);
    xhr.send(body);
  });
}
