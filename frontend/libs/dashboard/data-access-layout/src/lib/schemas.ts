import * as z from 'zod/mini';

/** `TileDto` (Identity.Core/DTO/DashboardLayoutDto.cs, HANDOFF 2026-12-06). */
const tileSchema = z.object({
  module: z.string(),
  x: z.number(),
  y: z.number(),
  w: z.number(),
  h: z.number(),
});

/**
 * `DashboardLayoutDto`: `version` 0 and empty `desktop` = nothing saved yet;
 * `mobile: null` = derive the phone layout from the desktop one.
 */
export const dashboardLayoutSchema = z.object({
  version: z.number(),
  desktop: z.array(tileSchema),
  mobile: z.nullable(z.array(tileSchema)),
  updatedAt: z.nullable(z.string()),
});

export type DashboardLayout = z.infer<typeof dashboardLayoutSchema>;
