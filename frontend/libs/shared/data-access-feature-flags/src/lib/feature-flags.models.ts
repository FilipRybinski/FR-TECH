import type { FeatureFlagsConfiguration } from '@fr-tech/shared/util-api-contracts/featureflags/types';

/**
 * A flag of the FeatureFlags service (`FeatureFlagsConfiguration` in
 * `microservices/FeatureFlags/FeatureFlags.Core/Configuration`). A new flag:
 * add the property there (appsettings + GitHub secret FEATUREFLAGS_SETTINGS),
 * run `npm run api:spec && npm run api:generate` and add its default below.
 * `dashboard`: the /app panel; `management`: the admin panel; `photoDrop`:
 * the "Zbiórka zdjęć" module.
 */
export type FeatureFlag = keyof FeatureFlagsConfiguration;

/**
 * Used when the backend cannot be reached at start: what is built and
 * released stays on (the /app panel), everything still in progress is off.
 */
export const DEFAULT_FEATURE_FLAGS: Readonly<FeatureFlagsConfiguration> = {
  dashboard: true,
  management: false,
  photoDrop: false,
};
