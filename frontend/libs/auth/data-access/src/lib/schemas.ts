import * as z from 'zod/mini';

/**
 * Error bodies of the Identity API: not part of the OpenAPI document, so written
 * here. Response schemas and types come from `@myapp/shared/util-api-contracts`
 * (docs/KONTRAKTY-API.md).
 *
 * 403 ACCOUNT_BLOCKED at sign-in: `blockedUntil` null = indefinitely,
 * `blockReason` only when the administrator chose to show it.
 */
export const accountBlockedSchema = z.object({
  code: z.literal('ACCOUNT_BLOCKED'),
  blockedUntil: z.optional(z.nullable(z.string())),
  blockReason: z.optional(z.nullable(z.string())),
});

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
