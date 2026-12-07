import * as z from 'zod/mini';

/**
 * Runtime contracts of the Identity API (Zod Mini: tree-shakable, small). Responses are parsed, so a
 * changed backend fails loudly here instead of deep in the UI. Types come from
 * the schemas (`z.infer`), so there is one source of truth.
 */
/** IdentityDto.preferences and the UpdatePreferences response (SPEC § 4.9). */
export const preferencesSchema = z.object({
  theme: z.enum(['light', 'dark', 'system']),
  language: z.enum(['pl', 'en']),
  emailNotifications: z.boolean(),
});

/** Roles of an account (HANDOFF 2026-12-06, decision D1: no Moderator). */
const userRoleSchema = z.enum(['User', 'Administrator']);

export const identitySchema = z.object({
  id: z.string().check(z.minLength(1)),
  email: z.string(),
  name: z.string(),
  surname: z.string(),
  /** Optional: older backends send no preferences (the local copy is kept). */
  preferences: z.optional(preferencesSchema),
  /** Optional for older backends: missing = `User`. */
  role: z.optional(userRoleSchema),
  /** Modules the administrator took away from this user (e.g. `dashboard`). */
  deniedModules: z.optional(z.array(z.string())),
  /** A Google account is connected (HANDOFF 2026-12-07); missing = not connected. */
  googleLinked: z.optional(z.boolean()),
});

/**
 * 403 ACCOUNT_BLOCKED at sign-in: `blockedUntil` null = indefinitely,
 * `blockReason` only when the administrator chose to show it.
 */
export const accountBlockedSchema = z.object({
  code: z.literal('ACCOUNT_BLOCKED'),
  blockedUntil: z.optional(z.nullable(z.string())),
  blockReason: z.optional(z.nullable(z.string())),
});

/** Unsubscribe: the address the link belongs to, masked (`a•••@przyklad.pl`). */
export const unsubscribeSchema = z.object({ maskedEmail: z.string() });

/** IsAuthorized: the user, or null (empty body) without a session. */
export const sessionSchema = z.nullable(identitySchema);

/** 400 `{ code, reason }`, e.g. InvalidCredentials. */
export const domainErrorSchema = z.object({
  code: z.string(),
  reason: z.optional(z.string()),
});

/** One field error of the new contract: `{ code, message, params }` (message localized). */
const fieldErrorSchema = z.object({
  code: z.string(),
  message: z.optional(z.string()),
});

/**
 * 400 validation, both formats during the backend migration:
 * - old ASP.NET ProblemDetails `{ errors: { Email: ['This email is already in use'] } }`,
 * - new `{ code: 'VALIDATION_FAILED', errors: { email: [{ code: 'EMAIL_TAKEN', message }] } }`.
 */
export const validationErrorSchema = z.object({
  errors: z.record(
    z.string(),
    z.union([z.array(z.union([z.string(), fieldErrorSchema])), z.string()]),
  ),
});

/**
 * Limits of the backend's SignUpValidator (the forms use the same): name and
 * surname 1–50 characters, password at least 8 with a digit.
 */
export const SIGN_UP_RULES: Readonly<{
  nameMax: number;
  passwordMin: number;
  passwordMax: number;
  emailMax: number;
}> = { nameMax: 50, passwordMin: 8, passwordMax: 128, emailMax: 254 };
