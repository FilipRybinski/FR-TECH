import type { CanDeactivateFn } from '@angular/router';

/** A page that knows whether it has edits and can ask the user before leaving. */
export interface HasUnsavedChanges {
  dirty(): boolean;
  /** Opens the "Masz niezapisane zmiany" dialog; resolves true when leaving is fine. */
  confirmLeave(): Promise<boolean>;
}

/** Route guard of the edit page: Stay or Discard and leave. */
export const unsavedChangesGuard: CanDeactivateFn<HasUnsavedChanges> = (
  page,
) => (page.dirty() ? page.confirmLeave() : true);

/** `beforeunload` handler for a tab close or reload while the form has edits. */
export function warnBeforeUnload(dirty: () => boolean): (e: Event) => void {
  return (event) => {
    if (dirty()) event.preventDefault();
  };
}
