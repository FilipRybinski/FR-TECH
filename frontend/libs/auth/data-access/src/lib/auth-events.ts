import { type } from '@ngrx/signals';
import { eventGroup } from '@ngrx/signals/events';

import type { IdentityDto } from '@fr-tech/shared/util-api-contracts/identity/types';

/**
 * Global auth events. AuthStore dispatches them; any store can react
 * (withReducer / withEventHandlers), e.g. clear its data on signedOut.
 */
export const authEvents = eventGroup({
  source: 'Auth',
  events: {
    signedIn: type<IdentityDto>(),
    signedOut: type<void>(),
  },
});
