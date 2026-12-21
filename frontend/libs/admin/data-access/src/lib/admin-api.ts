import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import type {
  AdminUserDto,
  AdminUserPageDto,
  AuditPageDto,
  BlockUserRequest,
  BulkResultDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';
import {
  zAdminUserDto,
  zAdminUserPageDto,
  zAuditPageDto,
  zBulkResultDto,
} from '@fr-tech/shared/util-api-contracts/identity/zod';
import type { GetMailerAdminDeliveriesResponse } from '@fr-tech/shared/util-api-contracts/mailer/types';
import { zGetMailerAdminDeliveriesResponse } from '@fr-tech/shared/util-api-contracts/mailer/zod';
import type {
  CreateAnnouncementRequest,
  DirectBatchResultDto,
  SendDirectBatchRequest,
  SentPageDto,
} from '@fr-tech/shared/util-api-contracts/notification/types';
import {
  zDirectBatchResultDto,
  zSentPageDto,
} from '@fr-tech/shared/util-api-contracts/notification/zod';
import { API_BASE_URL, apiUrl } from '@fr-tech/shared/util-config';
import { firstValueFrom, type Observable } from 'rxjs';

import type { AdminUserFilter, BulkAction, SentFilter } from './models';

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
  ): Promise<AdminUserPageDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(USERS), {
        params: params({ ...this.filterParams(filter), cursor, limit }),
      }),
    );
    return zAdminUserPageDto.parse(body);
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

  async getUser(id: string): Promise<AdminUserDto> {
    return zAdminUserDto.parse(
      await firstValueFrom(this.http.get<unknown>(this.url(`${USERS}/${id}`))),
    );
  }

  async audit(id: string, cursor: string | null): Promise<AuditPageDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url(`${USERS}/${id}/audit`), {
        params: params({ cursor }),
      }),
    );
    return zAuditPageDto.parse(body);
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

  changeRole(id: string, role: AdminUserDto['role']): Promise<AdminUserDto> {
    return this.userCall(
      this.http.put<unknown>(this.url(`${USERS}/${id}/role`), { role }),
    );
  }

  setModules(
    id: string,
    deniedModules: readonly string[],
  ): Promise<AdminUserDto> {
    return this.userCall(
      this.http.put<unknown>(this.url(`${USERS}/${id}/modules`), {
        deniedModules,
      }),
    );
  }

  block(id: string, request: BlockUserRequest): Promise<AdminUserDto> {
    return this.userCall(
      this.http.post<unknown>(this.url(`${USERS}/${id}/block`), request),
    );
  }

  unblock(id: string): Promise<AdminUserDto> {
    return this.userCall(
      this.http.delete<unknown>(this.url(`${USERS}/${id}/block`)),
    );
  }

  /** Soft delete: restorable for 30 days (decision D3). */
  async deleteUser(id: string): Promise<void> {
    await firstValueFrom(this.http.delete<unknown>(this.url(`${USERS}/${id}`)));
  }

  disableTwoFactor(id: string): Promise<AdminUserDto> {
    return this.userCall(
      this.http.post<unknown>(
        this.url(`${USERS}/${id}/two-factor/disable`),
        null,
      ),
    );
  }

  restore(id: string): Promise<AdminUserDto> {
    return this.userCall(
      this.http.post<unknown>(this.url(`${USERS}/${id}/restore`), null),
    );
  }

  async bulk(
    action: BulkAction,
    ids: readonly string[],
    block?: BlockUserRequest,
  ): Promise<BulkResultDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url(`${USERS}/bulk`), {
        action,
        ids,
        block: block ?? null,
      }),
    );
    return zBulkResultDto.parse(body);
  }

  async sent(
    filter: SentFilter,
    cursor: string | null,
    limit = 20,
  ): Promise<SentPageDto> {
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
    return zSentPageDto.parse(body);
  }

  async emailDeliveries(): Promise<GetMailerAdminDeliveriesResponse> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Mailer/admin/deliveries')),
    );
    return zGetMailerAdminDeliveriesResponse.parse(body);
  }

  async createAnnouncement(request: CreateAnnouncementRequest): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url('Notification/announcements'), request),
    );
  }

  async sendDirectBatch(
    request: SendDirectBatchRequest,
  ): Promise<DirectBatchResultDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Notification/direct/batch'), request),
    );
    return zDirectBatchResultDto.parse(body);
  }

  /** "Wycofaj": hides an announcement or update from everybody. */
  async withdraw(id: string): Promise<void> {
    await firstValueFrom(
      this.http.delete<unknown>(this.url(`Notification/announcements/${id}`)),
    );
  }

  private async userCall(request: Observable<unknown>): Promise<AdminUserDto> {
    return zAdminUserDto.parse(await firstValueFrom(request));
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
