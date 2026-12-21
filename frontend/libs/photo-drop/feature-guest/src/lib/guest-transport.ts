import { HttpErrorResponse } from '@angular/common/http';
import type {
  CloudChunkResult,
  CloudUpload,
  PhotoDropPublicApi,
} from '@fr-tech/photo-drop/data-access';
import {
  UploadError,
  type UploadFailure,
  type UploadSession,
  type UploadTransport,
} from '@fr-tech/photo-drop/util-upload';
import { apiErrorCode } from '@fr-tech/shared/util-config';

/** Errors that end the whole page (event closed, cloud gone): the page switches its state. */
const EVENT_CODES = new Set([
  'EVENT_CLOSED',
  'EVENT_NOT_FOUND',
  'STORAGE_UNAVAILABLE',
  // The owner changed the PIN: the saved token is useless, the page asks for the new one.
  'PIN_REQUIRED',
]);

export interface GuestTransportOptions {
  code: string;
  deviceId: string;
  api: Pick<
    PhotoDropPublicApi,
    'start' | 'chunk' | 'progress' | 'complete' | 'abort'
  >;
  cloud: Pick<CloudUpload, 'put' | 'query'>;
  pinToken: () => string | null;
  /** The event closed, its cloud stopped or its PIN changed while sending. */
  eventError: (code: string) => void;
}

/** What the queue should do after a failed call to our server. */
export function serverFailure(error: unknown): UploadFailure {
  if (!(error instanceof HttpErrorResponse)) return { kind: 'retry' };
  const code = apiErrorCode(error);
  if (error.status === 0 || error.status === 429 || error.status >= 500)
    return { kind: 'retry' };
  if (code === 'UPLOAD_NOT_FOUND') return { kind: 'session' };
  if (code === 'UPLOAD_NOT_FINISHED') return { kind: 'retry' };
  return { kind: 'fatal', code: code ?? 'unknown' };
}

/** What the queue should do after an answer of the cloud to a direct chunk. */
export function cloudFailure(result: CloudChunkResult): UploadFailure | null {
  const { status } = result;
  if (status === 308 || (status >= 200 && status < 300)) return null;
  if (status === 0 || status === 429 || status >= 500) return { kind: 'retry' };
  // The cloud forgot the session (expired after a week, or cancelled): start again.
  if (status === 404 || status === 410) return { kind: 'session' };
  return { kind: 'fatal', code: 'UPLOAD_REJECTED' };
}

/**
 * The HTTP side of the guest upload queue: `direct` sends chunks straight to
 * the cloud session URL, `proxy` through PhotoDrop. Session URLs stay in this browser.
 */
export function guestTransport(
  options: GuestTransportOptions,
): UploadTransport {
  const { code, deviceId, api, cloud } = options;

  const server = async <T>(call: () => Promise<T>): Promise<T> => {
    try {
      return await call();
    } catch (error) {
      const code = apiErrorCode(error);
      if (code && EVENT_CODES.has(code)) options.eventError(code);
      throw new UploadError(serverFailure(error));
    }
  };

  const fromCloud = (result: CloudChunkResult): number => {
    const failure = cloudFailure(result);
    if (failure) throw new UploadError(failure);
    return result.received;
  };

  return {
    async start(file, guestName): Promise<UploadSession> {
      const started = await server(() =>
        api.start(code, {
          fileName: file.name,
          mimeType: file.type,
          size: file.size,
          deviceId,
          guestName,
          pinToken: options.pinToken(),
        }),
      );
      return {
        uploadId: started.uploadId,
        mode: started.mode,
        uploadUrl: started.uploadUrl,
        headers: started.headers ?? {},
        chunkSize: started.chunkSize,
      };
    },

    async put(session, chunk, start, _end, total, onProgress): Promise<number> {
      if (session.mode === 'direct' && session.uploadUrl) {
        return fromCloud(
          await cloud.put(
            session.uploadUrl,
            session.headers,
            chunk,
            start,
            total,
            onProgress,
          ),
        );
      }
      return server(() =>
        api.chunk(code, session.uploadId, deviceId, start, chunk, onProgress),
      );
    },

    async query(session, total): Promise<number> {
      if (session.mode === 'direct' && session.uploadUrl) {
        return fromCloud(await cloud.query(session.uploadUrl, total));
      }
      return server(() => api.progress(code, session.uploadId, deviceId));
    },

    complete(session) {
      return server(() => api.complete(code, session.uploadId, deviceId));
    },

    async abort(session): Promise<void> {
      await api.abort(code, session.uploadId, deviceId);
    },
  };
}
