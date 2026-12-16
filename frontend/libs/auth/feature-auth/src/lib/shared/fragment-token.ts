/**
 * Reads the token from the `#token=…` fragment of an e-mail link and removes
 * it from the address bar and from `history.state` at once. Never stored or
 * logged: only the caller's variable keeps it (SPEC § 4.4c).
 */
export function takeTokenFromHash(document: Document): string | null {
  const win = document.defaultView;
  if (!win) return null;
  const token = new URLSearchParams(win.location.hash.replace(/^#/, '')).get(
    'token',
  );
  if (win.location.hash) {
    win.history.replaceState(
      null,
      '',
      win.location.pathname + win.location.search,
    );
  }
  return token ? token : null;
}
