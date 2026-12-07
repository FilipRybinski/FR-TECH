import * as z from 'zod/mini';

/**
 * Feature flags of the FeatureFlags service (`FeatureFlagsConfiguration` in
 * `microservices/FeatureFlags/FeatureFlags.Core/Configuration`), camelCase.
 * A new flag: add the property there (appsettings + GitHub secret
 * FEATUREFLAGS_SETTINGS) and its name here.
 */
/** `dashboard`: the /app panel; `management`: the admin panel; `photoDrop`: the "Zbiórka zdjęć" module. */
export type FeatureFlag = 'dashboard' | 'management' | 'photoDrop';

export type FeatureFlagMap = Readonly<Record<FeatureFlag, boolean>>;

/**
 * Used when the backend cannot be reached at start: what is built and
 * released stays on (the /app panel), everything still in progress is off.
 */
export const DEFAULT_FEATURE_FLAGS: FeatureFlagMap = {
  dashboard: true,
  management: false,
  photoDrop: false,
};

/** A flag the backend does not send (yet) is off. */
const flag = z._default(z.boolean(), false);

/** Response of GET /FeatureFlags/GetFeatureFlags; unknown flags are ignored. */
export const featureFlagsSchema = z.object({
  dashboard: flag,
  management: flag,
  photoDrop: flag,
});
