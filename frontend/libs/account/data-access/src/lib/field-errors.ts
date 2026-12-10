import { HttpErrorResponse } from '@angular/common/http';

import { fieldErrorsSchema } from './schemas';

/**
 * First backend error code of each field of a 400 `VALIDATION_FAILED`
 * (`{ name: 'NotEmpty', surname: 'INVALID_CHARACTERS' }`). Empty for any other
 * error; those go to the global snackbar.
 */
export function fieldErrorCodes(error: unknown): Record<string, string> {
  if (!(error instanceof HttpErrorResponse) || error.status !== 400) return {};
  const parsed = fieldErrorsSchema.safeParse(error.error);
  if (!parsed.success) return {};
  const codes: Record<string, string> = {};
  for (const [field, errors] of Object.entries(parsed.data.errors)) {
    const first = errors[0];
    if (first) codes[field] = first.code;
  }
  return codes;
}
