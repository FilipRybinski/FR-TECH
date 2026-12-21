import { HttpClient, type HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import type { GridTile } from '@fr-tech/dashboard/util-grid';
import type { DashboardLayoutDto } from '@fr-tech/shared/util-api-contracts/identity/types';
import { zDashboardLayoutDto } from '@fr-tech/shared/util-api-contracts/identity/zod';
import { API_BASE_URL, apiUrl, errorToast } from '@fr-tech/shared/util-config';
import { firstValueFrom } from 'rxjs';

/** The store shows its own messages (409 is not an error for the user). */
const SILENT: HttpContext = errorToast('none');

/** `GET/PUT /Identity/Dashboard` (HANDOFF "Zmiany kontraktu" 2026-12-06). */
@Service()
export class DashboardLayoutApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  async get(): Promise<DashboardLayoutDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(apiUrl(this.baseUrl, 'Identity/Dashboard'), {
        context: SILENT,
      }),
    );
    return zDashboardLayoutDto.parse(body);
  }

  /** 409 `DASHBOARD_CONFLICT` when `version` is not the current one. */
  async save(
    version: number,
    desktop: readonly GridTile[],
    mobile: readonly GridTile[] | null,
  ): Promise<DashboardLayoutDto> {
    const body = await firstValueFrom(
      this.http.put<unknown>(
        apiUrl(this.baseUrl, 'Identity/Dashboard'),
        { version, desktop, mobile },
        { context: SILENT },
      ),
    );
    return zDashboardLayoutDto.parse(body);
  }
}
