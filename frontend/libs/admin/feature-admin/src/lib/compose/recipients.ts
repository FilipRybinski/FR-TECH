import * as z from 'zod/mini';

/** A chosen recipient (chip). */
export interface Recipient {
  id: string;
  name: string;
  email: string;
}

const recipientsSchema = z.array(
  z.object({ id: z.string(), name: z.string(), email: z.string() }),
);

/**
 * Recipients handed over by the user list ("Wyślij wiadomość"): navigation
 * state `{ recipients }`. Anything else is ignored.
 */
export function recipientsFromState(state: unknown): Recipient[] {
  const parsed = z.object({ recipients: recipientsSchema }).safeParse(state);
  return parsed.success ? parsed.data.recipients : [];
}
