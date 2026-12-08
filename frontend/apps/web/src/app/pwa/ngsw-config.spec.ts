import config from '../../../ngsw-config.json';

/**
 * The service worker must never answer API calls from a cache or with the
 * app page (DASHBOARD-AND-PHOTO-DROP § 7): OAuth callbacks and guest uploads go
 * to PhotoDrop, files go straight to the cloud.
 */
describe('ngsw-config', () => {
  const groups: { urls?: string[] }[] =
    'dataGroups' in config && Array.isArray(config.dataGroups)
      ? config.dataGroups
      : [];
  const cachedUrls = groups.flatMap((group) => group.urls ?? []);

  it('caches no API or cloud upload responses', () => {
    for (const url of cachedUrls) {
      expect(url).not.toMatch(
        /PhotoDrop|Identity|googleapis\.com\/upload|www\.googleapis\.com/,
      );
    }
  });

  it('does not serve the app page for backend navigations (OAuth callback)', () => {
    expect(config.navigationUrls).toContain('!/PhotoDrop/**');
    expect(config.navigationUrls).toContain('!/Identity/**');
  });
});
