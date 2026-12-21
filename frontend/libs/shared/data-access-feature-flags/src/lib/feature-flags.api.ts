import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import type { FeatureFlagsConfiguration } from '@fr-tech/shared/util-api-contracts/featureflags/types';
import { zFeatureFlagsConfiguration } from '@fr-tech/shared/util-api-contracts/featureflags/zod';
import { API_BASE_URL, apiUrl, errorToast } from '@fr-tech/shared/util-config';
import { firstValueFrom } from 'rxjs';

/** HTTP client of the FeatureFlags service (through the Gateway). */
@Service()
export class FeatureFlagsApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  /** Global flags from the service config. Silent: a failure falls back to the defaults. */
  async getFeatureFlags(): Promise<FeatureFlagsConfiguration> {
    const body = await firstValueFrom(
      this.http.get<unknown>(
        apiUrl(this.baseUrl, 'FeatureFlags/GetFeatureFlags'),
        { context: errorToast('none') },
      ),
    );
    return zFeatureFlagsConfiguration.parse(body);
  }
}
