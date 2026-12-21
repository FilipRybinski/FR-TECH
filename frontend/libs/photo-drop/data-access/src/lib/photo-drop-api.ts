import { HttpClient, type HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import {
  zAuthorizationUrlDto,
  zDeleteUploadsResultDto,
  zEventFullStatsDto,
  zOwnFolderDto,
  zPendingConnectionDto,
  zPhotoDropSummaryDto,
  zPhotoEventDto,
  zPhotoEventPageDto,
  zProviderDto,
  zQuotaDto,
  zTestResultDto,
  zTestStartDto,
  zUploadPageDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/zod';
import { API_BASE_URL, apiUrl, errorToast } from '@fr-tech/shared/util-config';
import { firstValueFrom } from 'rxjs';
import type {
  DeleteUploadsResultDto,
  EventFullStatsDto,
  OwnFolderDto,
  PendingConnectionDto,
  PhotoDropSummaryDto,
  PhotoEventDto,
  PhotoEventPageDto,
  ProviderDto,
  QuotaDto,
  TestResultDto,
  TestStartDto,
  UpdatePhotoEventRequest,
  UploadPageDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';
import * as z from 'zod/mini';

import type { EventsFilter } from './models';

/** The page shows 4xx itself (form errors, CONNECTION_NOT_TESTED…). */
const OWN_ERRORS: HttpContext = errorToast('unexpected');

/** Where a connection test runs: the wizard or an existing event. */
export type TestTarget =
  { kind: 'pending'; id: string } | { kind: 'event'; id: string };

/**
 * Organizer endpoints of PhotoDrop (HANDOFF "Zmiany kontraktu" 2026-12-06).
 * Every response is parsed with the Zod schema of the contract.
 */
@Service()
export class PhotoDropApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  private url(path: string): string {
    return apiUrl(this.baseUrl, `PhotoDrop/${path}`);
  }

  private async get<T>(
    path: string,
    schema: z.ZodMiniType<T>,
    params?: Record<string, string>,
  ): Promise<T> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(path), { params, context: OWN_ERRORS }),
    );
    return schema.parse(body);
  }

  private async send<T>(
    method: 'POST' | 'PUT',
    path: string,
    schema: z.ZodMiniType<T>,
    body: unknown = {},
    context: HttpContext = OWN_ERRORS,
  ): Promise<T> {
    const response = await firstValueFrom(
      this.http.request<unknown>(method, this.url(path), { body, context }),
    );
    return schema.parse(response);
  }

  private async remove(path: string): Promise<void> {
    await firstValueFrom(
      this.http.delete(this.url(path), { context: OWN_ERRORS }),
    );
  }

  // ---- providers and the wizard connection

  providers(): Promise<ProviderDto[]> {
    return this.get('providers', z.array(zProviderDto));
  }

  /** `location.href` goes to the returned URL (consent screen of the cloud). */
  async startConnection(
    provider: ProviderDto['key'],
    returnTo: string,
    eventId?: string,
  ): Promise<string> {
    const body = await this.send(
      'POST',
      `connections/${provider}/start`,
      zAuthorizationUrlDto,
      {
        returnTo,
        eventId: eventId ?? null,
      },
    );
    return body.authorizationUrl;
  }

  pendingConnection(id: string): Promise<PendingConnectionDto> {
    return this.get(`pending-connections/${id}`, zPendingConnectionDto);
  }

  cancelConnection(id: string): Promise<void> {
    return this.remove(`pending-connections/${id}`);
  }

  folders(id: string): Promise<OwnFolderDto[]> {
    return this.get(
      `pending-connections/${id}/folders`,
      z.array(zOwnFolderDto),
    );
  }

  setFolder(
    id: string,
    folder: { mode: 'new' | 'existing'; folderId: string | null; name: string },
  ): Promise<PendingConnectionDto> {
    return this.send(
      'PUT',
      `pending-connections/${id}/folder`,
      zPendingConnectionDto,
      folder,
    );
  }

  quota(id: string): Promise<QuotaDto> {
    return this.get(`pending-connections/${id}/quota`, zQuotaDto);
  }

  // ---- connection test (wizard or event)

  private testPath(target: TestTarget): string {
    return target.kind === 'pending'
      ? `pending-connections/${target.id}/test`
      : `events/${target.id}/storage/test`;
  }

  startTest(target: TestTarget): Promise<TestStartDto> {
    return this.send('POST', this.testPath(target), zTestStartDto, {});
  }

  completeTest(
    target: TestTarget,
    testId: string,
    browserOk: boolean,
    durationMs: number | null,
  ): Promise<TestResultDto> {
    return this.send(
      'POST',
      `${this.testPath(target)}/${testId}/complete`,
      zTestResultDto,
      {
        browserOk,
        durationMs,
      },
    );
  }

  /** Browser step of a proxy test: the whole test file through PhotoDrop. */
  async testChunk(proxyPath: string, bytes: Blob): Promise<void> {
    await firstValueFrom(
      this.http.put(apiUrl(this.baseUrl, proxyPath), bytes, {
        params: { offset: '0' },
        headers: { 'Content-Type': 'application/octet-stream' },
        context: errorToast('none'),
      }),
    );
  }

  // ---- events

  events(
    status: EventsFilter,
    q: string,
    cursor: string | null,
  ): Promise<PhotoEventPageDto> {
    const params: Record<string, string> = { status };
    if (q) params['q'] = q;
    if (cursor) params['cursor'] = cursor;
    return this.get('events', zPhotoEventPageDto, params);
  }

  event(id: string): Promise<PhotoEventDto> {
    return this.get(`events/${id}`, zPhotoEventDto);
  }

  createEvent(
    form: UpdatePhotoEventRequest,
    pendingConnectionId: string,
  ): Promise<PhotoEventDto> {
    return this.send('POST', 'events', zPhotoEventDto, {
      ...form,
      pendingConnectionId,
    });
  }

  updateEvent(
    id: string,
    form: UpdatePhotoEventRequest,
  ): Promise<PhotoEventDto> {
    return this.send('PUT', `events/${id}`, zPhotoEventDto, form);
  }

  deleteEvent(id: string): Promise<void> {
    return this.remove(`events/${id}`);
  }

  close(id: string, archive: boolean): Promise<PhotoEventDto> {
    return this.send('POST', `events/${id}/close`, zPhotoEventDto, {
      archive,
    });
  }

  reopen(
    id: string,
    pendingConnectionId: string,
    closesAt: string | null,
  ): Promise<PhotoEventDto> {
    return this.send('POST', `events/${id}/reopen`, zPhotoEventDto, {
      pendingConnectionId,
      closesAt,
    });
  }

  /** Switches the e-mail reminder 24 h before `closesAt` on or off (409 `END_REMINDER_UNAVAILABLE`). */
  setEndReminder(id: string, enabled: boolean): Promise<PhotoEventDto> {
    return this.send('PUT', `events/${id}/end-reminder`, zPhotoEventDto, {
      enabled,
    });
  }

  archive(id: string): Promise<PhotoEventDto> {
    return this.send('POST', `events/${id}/archive`, zPhotoEventDto);
  }

  restore(id: string): Promise<PhotoEventDto> {
    return this.send('POST', `events/${id}/restore`, zPhotoEventDto);
  }

  rotateCode(id: string): Promise<PhotoEventDto> {
    return this.send('POST', `events/${id}/rotate-code`, zPhotoEventDto);
  }

  replaceStorage(
    id: string,
    pendingConnectionId: string,
  ): Promise<PhotoEventDto> {
    return this.send('PUT', `events/${id}/storage`, zPhotoEventDto, {
      pendingConnectionId,
    });
  }

  async setCover(id: string, file: Blob): Promise<PhotoEventDto> {
    const body = await firstValueFrom(
      this.http.put<unknown>(this.url(`events/${id}/cover`), file, {
        headers: { 'Content-Type': file.type || 'image/jpeg' },
        context: OWN_ERRORS,
      }),
    );
    return zPhotoEventDto.parse(body);
  }

  async removeCover(id: string): Promise<PhotoEventDto> {
    const body = await firstValueFrom(
      this.http.delete<unknown>(this.url(`events/${id}/cover`), {
        context: OWN_ERRORS,
      }),
    );
    return zPhotoEventDto.parse(body);
  }

  uploads(id: string, cursor: string | null): Promise<UploadPageDto> {
    return this.get(
      `events/${id}/uploads`,
      zUploadPageDto,
      cursor ? { cursor } : undefined,
    );
  }

  deleteUpload(id: string, uploadId: string): Promise<void> {
    return this.remove(`events/${id}/uploads/${uploadId}`);
  }

  /** Image URL for `<img>`: fetched live from the cloud, never cached. */
  thumbnailUrl(id: string, uploadId: string): string {
    return this.url(`events/${id}/uploads/${uploadId}/thumbnail`);
  }

  /** Large image of the owner's viewer: never the original, the thumbnail is the fallback. */
  previewUrl(id: string, uploadId: string): string {
    return this.url(`events/${id}/uploads/${uploadId}/preview`);
  }

  /** Cover of the event; `version` busts the 5 minute public cache after a change. */
  coverUrl(code: string, version?: string | number | null): string {
    const base = this.url(`e/${code}/cover`);
    return version == null ? base : `${base}?v=${encodeURIComponent(version)}`;
  }

  /** Bulk delete (1..100 unique ids): 200 with the partial result, per id `failed[].code`. */
  deleteUploads(
    id: string,
    ids: readonly string[],
  ): Promise<DeleteUploadsResultDto> {
    return this.send(
      'POST',
      `events/${id}/uploads/delete`,
      zDeleteUploadsResultDto,
      { ids },
    );
  }

  stats(id: string): Promise<EventFullStatsDto> {
    return this.get(`events/${id}/stats`, zEventFullStatsDto);
  }

  /** Dashboard tile: in the background, no snackbar. */
  async summary(): Promise<PhotoDropSummaryDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('summary'), {
        context: errorToast('none'),
      }),
    );
    return zPhotoDropSummaryDto.parse(body);
  }
}
