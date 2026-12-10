/** Deactivation / deletion: `done` at once, or `emailed` a confirmation link (account without a password). */
export type AccountActionOutcome =
  { kind: 'done'; deletionAt: string | null } | { kind: 'emailed' };
