import type { Params } from '@angular/router';
import { parseEventsFilter } from '@fr-tech/photo-drop/data-access';

/** The list's `?status=&q=&view=` as router params (restores the list on "back"). */
export function listQueryParams(
  status: string | undefined,
  q: string | undefined,
  view: string | undefined,
): Params {
  const query: Params = {};
  if (status) query['status'] = parseEventsFilter(status);
  if (q) query['q'] = q;
  if (view) query['view'] = view === 'list' ? 'list' : 'cards';
  return query;
}
