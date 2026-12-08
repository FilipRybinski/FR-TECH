import * as z from 'zod/mini';

/**
 * Field errors of `VALIDATION_FAILED`: `{ errors: { name: [{ code }] } }`.
 * Error bodies are not in the OpenAPI document (written by the shared
 * ExceptionMiddleware), so this schema stays hand-written. Response schemas
 * come from `@myapp/shared/util-api-contracts` (docs/KONTRAKTY-API.md).
 */
export const fieldErrorsSchema = z.object({
  errors: z.record(z.string(), z.array(z.object({ code: z.string() }))),
});
