import { readSidebarCollapsed, writeSidebarCollapsed } from './sidebar-storage';

/** The visitor accepted functional storage in the cookie banner. */
function acceptFunctionalStorage(): void {
  localStorage.setItem(
    'cookie-consent',
    JSON.stringify({
      version: 1,
      functional: true,
      decidedAt: new Date().toISOString(),
    }),
  );
}

describe('sidebar storage', () => {
  afterEach(() => localStorage.clear());

  it('is expanded by default', () => {
    expect(readSidebarCollapsed()).toBe(false);
  });

  it('remembers the collapsed state with functional consent', () => {
    acceptFunctionalStorage();
    writeSidebarCollapsed(true);
    expect(readSidebarCollapsed()).toBe(true);
    writeSidebarCollapsed(false);
    expect(readSidebarCollapsed()).toBe(false);
  });

  it('does not remember it without functional consent', () => {
    writeSidebarCollapsed(true);
    expect(readSidebarCollapsed()).toBe(false);
  });
});
