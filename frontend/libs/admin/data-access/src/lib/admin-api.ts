import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { API_BASE_URL, apiUrl } from '@myapp/shared/util-config';
import { firstValueFrom, type Observable } from 'rxjs';

import type {
  AdminUser,
  AdminUserFilter,
  AdminUserPage,
  AnnouncementRequest,
  AuditPage,
  BlockUserRequest,
  BulkAction,
  BulkResult,
  DirectBatchRequest,
  DirectBatchResult,
  SentFilter,
  SentPage,
} from './models';
import {
  adminUserPageSchema,
  adminUserSchema,
  auditPageSchema,
  bulkResultSchema,
  directBatchResultSchema,
  sentPageSchema,
} from './schemas';

const USERS = 'Identity/admin/users';

/** Query string without empty values (the backend treats a missing filter as "all"). */
function params(
  values: Record<string, string | number | null | undefined>,
): Record<string, string | number> {
  const result: Record<string, string | number> = {};
  for (const [key, value] of Object.entries(values)) {
    if (value !== null && value !== undefined && value !== '') {
      result[key] = value;
    }
  }
  return result;
}

/**
 * HTTP client of the admin panel: Identity `/Identity/admin/users/**` and the
 * Notification admin endpoints (HANDOFF 2026-12-06). Responses parsed with Zod.
 * Failures go to the global snackbar with the backend's localized `reason`
 * (CANNOT_MODIFY_YOURSELF, LAST_ADMINISTRATOR, TOO_MANY_ATTEMPTS...).
 */
@Service()
export class AdminApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  async listUsers(
    filter: AdminUserFilter,
    cursor: string | null,
    limit = 20,
  ): Promise<AdminUserPage> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(USERS), {
        params: params({ ...this.filterParams(filter), cursor, limit }),
      }),
    );
    return adminUserPageSchema.parse(body);
  }

  /** CSV with the same filters (UTF-8 with BOM), as a file to save. */
  exportUsers(filter: AdminUserFilter): Promise<Blob> {
    return firstValueFrom(
      this.http.get(this.url(`${USERS}/export`), {
        params: params(this.filterParams(filter)),
        responseType: 'blob',
      }),
    );
  }

  async getUser(id: string): Promise<AdminUser> {
    return adminUserSchema.parse(
      await firstValueFrom(this.http.get<unknown>(this.url(`${USERS}/${id}`))),
    );
  }

  async audit(id: string, cursor: string | null): Promise<AuditPage> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(`${USERS}/${id}/audit`), {
        params: params({ cursor }),
      }),
    );
    return auditPageSchema.parse(body);
  }

  async confirmEmail(id: string): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url(`${USERS}/${id}/confirm-email`), null),
    );
  }

  async resendConfirmation(id: string): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(
        this.url(`${USERS}/${id}/resend-confirmation`),
        null,
      ),
    );
  }

  changeRole(id: string, role: AdminUser['role']): Promise<AdminUser> {
    return this.userCall(
      this.http.put<unknown>(this.url(`${USERS}/${id}/role`), { role }),
    );
  }

  setModules(id: string, deniedModules: readonly string[]): Promise<AdminUser> {
    return this.userCall(
      this.http.put<unknown>(this.url(`${USERS}/${id}/modules`), {
        deniedModules,
      }),
    );
  }

  block(id: string, request: BlockUserRequest): Promise<AdminUser> {
    return this.userCall(
      this.http.post<unknown>(this.url(`${USERS}/${id}/block`), request),
    );
  }

  unblock(id: string): Promise<AdminUser> {
    return this.userCall(
      this.http.delete<unknown>(this.url(`${USERS}/${id}/block`)),
    );
  }

  /** Soft delete: restorable for 30 days (decision D3). */
  async deleteUser(id: string): Promise<void> {
    await firstValueFrom(this.http.delete<unknown>(this.url(`${USERS}/${id}`)));
  }

  restore(id: string): Promise<AdminUser> {
    return this.userCall(
      this.http.post<unknown>(this.url(`${USERS}/${id}/restore`), null),
    );
  }

  async bulk(
    action: BulkAction,
    ids: readonly string[],
    block?: BlockUserRequest,
  ): Promise<BulkResult> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url(`${USERS}/bulk`), {
        action,
        ids,
        block: block ?? null,
      }),
    );
    return bulkResultSchema.parse(body);
  }

  async sent(
    filter: SentFilter,
    cursor: string | null,
    limit = 20,
  ): Promise<SentPage> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Notification/admin/sent'), {
        params: params({
          type: filter.type,
          query: filter.query.trim(),
          cursor,
          limit,
        }),
      }),
    );
    return sentPageSchema.parse(body);
  }

  async createAnnouncement(request: AnnouncementRequest): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url('Notification/announcements'), request),
    );
  }

  async sendDirectBatch(
    request: DirectBatchRequest,
  ): Promise<DirectBatchResult> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Notification/direct/batch'), request),
    );
    return directBatchResultSchema.parse(body);
  }

  /** "Wycofaj": hides an announcement or update from everybody. */
  async withdraw(id: string): Promise<void> {
    await firstValueFrom(
      this.http.delete<unknown>(this.url(`Notification/announcements/${id}`)),
    );
  }

  private async userCall(request: Observable<unknown>): Promise<AdminUser> {
    return adminUserSchema.parse(await firstValueFrom(request));
  }

  private filterParams(filter: AdminUserFilter): Record<string, string | null> {
    return {
      query: filter.query.trim(),
      status: filter.status,
      role: filter.role,
    };
  }

  private url(path: string): string {
    return apiUrl(this.baseUrl, path);
  }
}
