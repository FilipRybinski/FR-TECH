import {
  HttpClient,
  type HttpContext,
  HttpErrorResponse,
  HttpHeaders,
} from '@angular/common/http';
import { inject, Service } from '@angular/core';
import {
  zDeviceStatusDto,
  zGuestEventDto,
  zPinTokenDto,
  zUploadCompletedDto,
  zUploadProgressDto,
  zUploadStartDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/zod';
import { API_BASE_URL, apiUrl, errorToast } from '@fr-tech/shared/util-config';
import { firstValueFrom } from 'rxjs';
import * as z from 'zod/mini';

import { xhrPut } from './xhr-put';
import type {
  GuestEventDto,
  UploadStartDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

/** Extra fields of PhotoDrop errors (`{ code, reason, ... }`). */
const guestErrorDetailsSchema = z.object({
  eventName: z.optional(z.string()),
  attemptsLeft: z.optional(z.number()),
  rejectReason: z.optional(z.string()),
});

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

  async event(code: string): Promise<GuestEventDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(code), { context: SILENT }),
    );
    return zGuestEventDto.parse(body);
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
    return zPinTokenDto.parse(body).pinToken;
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
    return zDeviceStatusDto.parse(body);
  }

  async start(code: string, request: UploadRequest): Promise<UploadStartDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url(code, '/uploads'), request, {
        context: SILENT,
      }),
    );
    return zUploadStartDto.parse(body);
  }

  /**
   * Proxy mode: one chunk through our server, nothing stored. Sent with
   * XMLHttpRequest for real upload progress (Fetch, the HttpClient backend,
   * reports none); errors come back as `HttpErrorResponse` like other calls.
   */
  async chunk(
    code: string,
    uploadId: string,
    deviceId: string,
    offset: number,
    bytes: Blob,
    onProgress?: (loaded: number) => void,
  ): Promise<number> {
    const url = `${this.url(code, `/uploads/${uploadId}/chunks`)}?${new URLSearchParams(
      { deviceId, offset: String(offset) },
    ).toString()}`;
    const answer = await xhrPut(url, bytes, {
      headers: { 'Content-Type': 'application/octet-stream' },
      onProgress,
    });
    if (answer.status < 200 || answer.status >= 300) {
      const retryAfter = answer.header('Retry-After');
      throw new HttpErrorResponse({
        status: answer.status,
        error: answer.body,
        url,
        headers: retryAfter
          ? new HttpHeaders({ 'Retry-After': retryAfter })
          : undefined,
      });
    }
    return zUploadProgressDto.parse(answer.body).receivedBytes;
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
    return zUploadProgressDto.parse(body).receivedBytes;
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
    return zUploadCompletedDto.parse(body);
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
