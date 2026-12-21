const CLOUD_HOST = 'drive.google.com';

/**
 * Link to the folder or file in the cloud, only when it is
 * `https://drive.google.com/...` (no credentials, default port); anything else
 * gives `null` and the button stays hidden (PLAN-MODUL-ZDJEC-UX § 5).
 */
export function cloudUrl(url: string | null | undefined): string | null {
  if (!url) return null;
  let parsed: URL;
  try {
    parsed = new URL(url);
  } catch {
    return null;
  }
  const ok =
    parsed.protocol === 'https:' &&
    parsed.hostname === CLOUD_HOST &&
    parsed.port === '' &&
    parsed.username === '' &&
    parsed.password === '';
  return ok ? parsed.href : null;
}
