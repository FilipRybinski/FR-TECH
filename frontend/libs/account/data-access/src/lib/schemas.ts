import * as z from 'zod/mini';

/**
 * Field errors of `VALIDATION_FAILED`: `{ errors: { name: [{ code }] } }`.
 * Error bodies are not in the OpenAPI document (written by the shared
 * ExceptionMiddleware), so this schema stays hand-written. Response schemas
 * come from `@fr-tech/shared/util-api-contracts` (docs/API-CONTRACTS.md).
 */
export const fieldErrorsSchema = z.object({
  errors: z.record(z.string(), z.array(z.object({ code: z.string() }))),
});
