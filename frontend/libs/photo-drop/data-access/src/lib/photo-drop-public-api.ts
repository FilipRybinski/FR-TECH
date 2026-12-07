import { HttpClient, type HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { API_BASE_URL, apiUrl, errorToast } from '@myapp/shared/util-config';
import { firstValueFrom } from 'rxjs';

import type { GuestEvent, UploadStart } from './models';
import {
  deviceStatusSchema,
  guestErrorDetailsSchema,
  guestEventSchema,
  pinTokenSchema,
  uploadCompletedSchema,
  uploadProgressSchema,
  uploadStartSchema,
} from './schemas';

/** The guest page shows every error itself (closed event, PIN, limits). */
const SILENT: HttpContext = errorToast('none');

export interface UploadRequest {
  fileName: string;
  mimeType: string;
  size: number;
  deviceId: string;
  guestName: string | null;
  pinToken: string | null;
}

/** Extra fields of a guest error: event name (410/503), PIN attempts, reject reason. */
export function guestErrorDetails(error: unknown): {
  eventName?: string;
  attemptsLeft?: number;
  rejectReason?: string;
} {
  const body =
    typeof error === 'object' && error !== null && 'error' in error
      ? error.error
      : null;
  const parsed = guestErrorDetailsSchema.safeParse(body);
  return parsed.success ? parsed.data : {};
}

/**
 * Anonymous guest endpoints of PhotoDrop (`/PhotoDrop/e/{code}`, HANDOFF
 * 2026-12-06). Session upload URLs never leave the browser of the guest.
 */
@Service()
export class PhotoDropPublicApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  private url(code: string, path = ''): string {
    return apiUrl(
      this.baseUrl,
      `PhotoDrop/e/${encodeURIComponent(code)}${path}`,
    );
  }

  async event(code: string): Promise<GuestEvent> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(code), { context: SILENT }),
    );
    return guestEventSchema.parse(body);
  }

  coverUrl(code: string): string {
    return this.url(code, '/cover');
  }

  async pin(code: string, pin: string, deviceId: string): Promise<string> {
    const body = await firstValueFrom(
      this.http.post<unknown>(
        this.url(code, '/pin'),
        { pin, deviceId },
        { context: SILENT },
      ),
    );
    return pinTokenSchema.parse(body).pinToken;
  }

  async device(
    code: string,
    deviceId: string,
  ): Promise<{ uploadedCount: number; remaining: number | null }> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(code, `/devices/${deviceId}`), {
        context: SILENT,
      }),
    );
    return deviceStatusSchema.parse(body);
  }

  async start(code: string, request: UploadRequest): Promise<UploadStart> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url(code, '/uploads'), request, {
        context: SILENT,
      }),
    );
    return uploadStartSchema.parse(body);
  }

  /** Proxy mode: one chunk through our server, nothing stored. */
  async chunk(
    code: string,
    uploadId: string,
    deviceId: string,
    offset: number,
    bytes: Blob,
  ): Promise<number> {
    const body = await firstValueFrom(
      this.http.put<unknown>(
        this.url(code, `/uploads/${uploadId}/chunks`),
        bytes,
        {
          params: { deviceId, offset: String(offset) },
          headers: { 'Content-Type': 'application/octet-stream' },
          context: SILENT,
        },
      ),
    );
    return uploadProgressSchema.parse(body).receivedBytes;
  }

  async progress(
    code: string,
    uploadId: string,
    deviceId: string,
  ): Promise<number> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(code, `/uploads/${uploadId}/progress`), {
        params: { deviceId },
        context: SILENT,
      }),
    );
    return uploadProgressSchema.parse(body).receivedBytes;
  }

  async complete(
    code: string,
    uploadId: string,
    deviceId: string,
  ): Promise<{ uploadedCount: number; remaining: number | null }> {
    const body = await firstValueFrom(
      this.http.post<unknown>(
        this.url(code, `/uploads/${uploadId}/complete`),
        { deviceId },
        { context: SILENT },
      ),
    );
    return uploadCompletedSchema.parse(body);
  }

  async abort(code: string, uploadId: string, deviceId: string): Promise<void> {
    await firstValueFrom(
      this.http.post(
        this.url(code, `/uploads/${uploadId}/abort`),
        { deviceId },
        { context: SILENT },
      ),
    );
  }
}
