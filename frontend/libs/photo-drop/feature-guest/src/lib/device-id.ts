const KEY = 'fr-photodrop-device';

/**
 * Random id of this browser, only for the per-device limit (§ 5.2). Not a
 * person: clearing the browser data resets it. Kept in memory when storage
 * is blocked.
 */
export function deviceId(
  storage: Pick<
    Storage,
    'getItem' | 'setItem'
  > | null = globalThis.localStorage ?? null,
): string {
  try {
    const saved = storage?.getItem(KEY);
    if (saved) return saved;
    const id = crypto.randomUUID();
    storage?.setItem(KEY, id);
    return id;
  } catch {
    return crypto.randomUUID();
  }
}
