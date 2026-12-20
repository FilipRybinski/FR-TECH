import type { Page, Route } from '@playwright/test';

interface GoogleLinkMockOptions {
  /** What `GET Identity/Google/Link` answers. */
  state?: 'ready' | 'expired' | 'unavailable';
  hasPassword?: boolean;
  /** `Confirm` answers 400 with this code once, or fails like a lost connection. */
  confirmError?: 'GOOGLE_LINK_EXPIRED' | 'GOOGLE_LINK_UNAVAILABLE' | 'network';
}

export interface GoogleLinkMock {
  confirms: () => number;
  declines: () => number;
}

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });
}

/** `/Identity/Google/Link*` of the pending Google connection (docs/ARCHITECTURE.md D-U6). Register after `mockIdentity`. */
export async function mockGoogleLink(
  page: Page,
  email: string,
  options: GoogleLinkMockOptions = {},
): Promise<GoogleLinkMock> {
  let confirms = 0;
  let declines = 0;
  let failure = options.confirmError;
  const state = options.state ?? 'ready';

  await page.route('**/Identity/Google/Link', (route) =>
    json(route, 200, {
      state,
      email: state === 'ready' ? email : null,
      hasPassword: state === 'ready' ? (options.hasPassword ?? true) : null,
    }),
  );
  await page.route('**/Identity/Google/Link/Confirm', (route) => {
    confirms++;
    if (failure) {
      const current = failure;
      failure = undefined;
      return current === 'network'
        ? route.abort('connectionfailed')
        : json(route, 400, { code: current });
    }
    return route.fulfill({ status: 204 });
  });
  await page.route('**/Identity/Google/Link/Decline', (route) => {
    declines++;
    return route.fulfill({ status: 204 });
  });
  return { confirms: () => confirms, declines: () => declines };
}
