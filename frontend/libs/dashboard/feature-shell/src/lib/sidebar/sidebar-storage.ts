import { functionalStorageAllowed } from '@fr-tech/shared/state';

/** localStorage key of the desktop sidebar state (SPEC § 4.5). */
const COLLAPSED_KEY = 'sidebar.collapsed';

/** Whether the user collapsed the desktop sidebar last time. */
export function readSidebarCollapsed(): boolean {
  try {
    return localStorage.getItem(COLLAPSED_KEY) === 'true';
  } catch {
    return false;
  }
}

/** Remembered only with functional cookie consent (cookie banner). */
export function writeSidebarCollapsed(collapsed: boolean): void {
  if (!functionalStorageAllowed()) return;
  try {
    localStorage.setItem(COLLAPSED_KEY, String(collapsed));
  } catch {
    // Private mode etc.: the state is just not remembered.
  }
}
