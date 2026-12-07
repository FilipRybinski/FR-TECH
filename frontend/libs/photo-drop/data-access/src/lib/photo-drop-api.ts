import { HttpClient, type HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { API_BASE_URL, apiUrl, errorToast } from '@myapp/shared/util-config';
import { firstValueFrom } from 'rxjs';
import * as z from 'zod/mini';

import type {
  EventFormRequest,
  EventPage,
  EventStats,
  EventStatus,
  OwnFolder,
  PendingConnection,
  PhotoDropSummary,
  PhotoEvent,
  Provider,
  ProviderKey,
  Quota,
  TestResult,
  TestStart,
  UploadPage,
} from './models';
import {
  authorizationUrlSchema,
  eventPageSchema,
  eventStatsSchema,
  ownFolderSchema,
  pendingConnectionSchema,
  photoEventSchema,
  providerSchema,
  quotaSchema,
  summarySchema,
  testResultSchema,
  testStartSchema,
  uploadPageSchema,
} from './schemas';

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

  providers(): Promise<Provider[]> {
    return this.get('providers', z.array(providerSchema));
  }

  /** `location.href` goes to the returned URL (consent screen of the cloud). */
  async startConnection(
    provider: ProviderKey,
    returnTo: string,
    eventId?: string,
  ): Promise<string> {
    const body = await this.send(
      'POST',
      `connections/${provider}/start`,
      authorizationUrlSchema,
      {
        returnTo,
        eventId: eventId ?? null,
      },
    );
    return body.authorizationUrl;
  }

  pendingConnection(id: string): Promise<PendingConnection> {
    return this.get(`pending-connections/${id}`, pendingConnectionSchema);
  }

  cancelConnection(id: string): Promise<void> {
    return this.remove(`pending-connections/${id}`);
  }

  folders(id: string): Promise<OwnFolder[]> {
    return this.get(
      `pending-connections/${id}/folders`,
      z.array(ownFolderSchema),
    );
  }

  setFolder(
    id: string,
    folder: { mode: 'new' | 'existing'; folderId: string | null; name: string },
  ): Promise<PendingConnection> {
    return this.send(
      'PUT',
      `pending-connections/${id}/folder`,
      pendingConnectionSchema,
      folder,
    );
  }

  quota(id: string): Promise<Quota> {
    return this.get(`pending-connections/${id}/quota`, quotaSchema);
  }

  // ---- connection test (wizard or event)

  private testPath(target: TestTarget): string {
    return target.kind === 'pending'
      ? `pending-connections/${target.id}/test`
      : `events/${target.id}/storage/test`;
  }

  startTest(target: TestTarget): Promise<TestStart> {
    return this.send('POST', this.testPath(target), testStartSchema, {});
  }

  completeTest(
    target: TestTarget,
    testId: string,
    browserOk: boolean,
    durationMs: number | null,
  ): Promise<TestResult> {
    return this.send(
      'POST',
      `${this.testPath(target)}/${testId}/complete`,
      testResultSchema,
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
    status: EventStatus,
    q: string,
    cursor: string | null,
  ): Promise<EventPage> {
    const params: Record<string, string> = { status };
    if (q) params['q'] = q;
    if (cursor) params['cursor'] = cursor;
    return this.get('events', eventPageSchema, params);
  }

  event(id: string): Promise<PhotoEvent> {
    return this.get(`events/${id}`, photoEventSchema);
  }

  createEvent(
    form: EventFormRequest,
    pendingConnectionId: string,
  ): Promise<PhotoEvent> {
    return this.send('POST', 'events', photoEventSchema, {
      ...form,
      pendingConnectionId,
    });
  }

  updateEvent(id: string, form: EventFormRequest): Promise<PhotoEvent> {
    return this.send('PUT', `events/${id}`, photoEventSchema, form);
  }

  deleteEvent(id: string): Promise<void> {
    return this.remove(`events/${id}`);
  }

  close(id: string, archive: boolean): Promise<PhotoEvent> {
    return this.send('POST', `events/${id}/close`, photoEventSchema, {
      archive,
    });
  }

  reopen(
    id: string,
    pendingConnectionId: string,
    closesAt: string | null,
  ): Promise<PhotoEvent> {
    return this.send('POST', `events/${id}/reopen`, photoEventSchema, {
      pendingConnectionId,
      closesAt,
    });
  }

  archive(id: string): Promise<PhotoEvent> {
    return this.send('POST', `events/${id}/archive`, photoEventSchema);
  }

  restore(id: string): Promise<PhotoEvent> {
    return this.send('POST', `events/${id}/restore`, photoEventSchema);
  }

  rotateCode(id: string): Promise<PhotoEvent> {
    return this.send('POST', `events/${id}/rotate-code`, photoEventSchema);
  }

  replaceStorage(id: string, pendingConnectionId: string): Promise<PhotoEvent> {
    return this.send('PUT', `events/${id}/storage`, photoEventSchema, {
      pendingConnectionId,
    });
  }

  async setCover(id: string, file: Blob): Promise<PhotoEvent> {
    const body = await firstValueFrom(
      this.http.put<unknown>(this.url(`events/${id}/cover`), file, {
        headers: { 'Content-Type': file.type || 'image/jpeg' },
        context: OWN_ERRORS,
      }),
    );
    return photoEventSchema.parse(body);
  }

  async removeCover(id: string): Promise<PhotoEvent> {
    const body = await firstValueFrom(
      this.http.delete<unknown>(this.url(`events/${id}/cover`), {
        context: OWN_ERRORS,
      }),
    );
    return photoEventSchema.parse(body);
  }

  uploads(id: string, cursor: string | null): Promise<UploadPage> {
    return this.get(
      `events/${id}/uploads`,
      uploadPageSchema,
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

  coverUrl(code: string): string {
    return this.url(`e/${code}/cover`);
  }

  stats(id: string): Promise<EventStats> {
    return this.get(`events/${id}/stats`, eventStatsSchema);
  }

  /** Dashboard tile: in the background, no snackbar. */
  async summary(): Promise<PhotoDropSummary> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('summary'), {
        context: errorToast('none'),
      }),
    );
    return summarySchema.parse(body);
  }
}
