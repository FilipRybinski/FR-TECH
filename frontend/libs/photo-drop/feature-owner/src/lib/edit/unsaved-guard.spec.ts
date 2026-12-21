import { describe, expect, it, vi } from 'vitest';
import { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';

import {
  type HasUnsavedChanges,
  unsavedChangesGuard,
  warnBeforeUnload,
} from './unsaved-guard';

function page(dirty: boolean, leave = true): HasUnsavedChanges {
  return { dirty: () => dirty, confirmLeave: () => Promise.resolve(leave) };
}

function run(p: HasUnsavedChanges) {
  const route = new ActivatedRouteSnapshot();
  const state: RouterStateSnapshot = Object.create(
    RouterStateSnapshot.prototype,
  );
  return unsavedChangesGuard(p, route, state, state);
}

describe('unsavedChangesGuard', () => {
  it('lets a clean page go without asking', () => {
    expect(run(page(false, false))).toBe(true);
  });

  it('asks about a page with changes and follows the answer', async () => {
    expect(await run(page(true, true))).toBe(true);
    expect(await run(page(true, false))).toBe(false);
  });
});

describe('warnBeforeUnload', () => {
  it('blocks closing the tab only while there are changes', () => {
    const event = new Event('beforeunload', { cancelable: true });
    const prevent = vi.spyOn(event, 'preventDefault');
    warnBeforeUnload(() => false)(event);
    expect(prevent).not.toHaveBeenCalled();
    warnBeforeUnload(() => true)(event);
    expect(prevent).toHaveBeenCalled();
  });
});
