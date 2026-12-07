import type { QueueRecord, QueueStorage } from './upload-queue';

const DB_NAME = 'fr-photo-drop';
const STORE = 'uploads';

function request<T>(req: IDBRequest<T>): Promise<T> {
  return new Promise((resolve, reject) => {
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}

function isRecord(
  value: unknown,
  scope: string,
): value is QueueRecord & { scope: string } {
  return (
    typeof value === 'object' &&
    value !== null &&
    'scope' in value &&
    value.scope === scope &&
    'file' in value &&
    value.file instanceof Blob
  );
}

/** Keeps the queue only in memory (no IndexedDB, private mode, tests). */
export function memoryQueueStorage(): QueueStorage {
  const records = new Map<string, QueueRecord>();
  return {
    all: async () => [...records.values()],
    put: async (record) => {
      records.set(record.id, record);
    },
    remove: async (id) => {
      records.delete(id);
    },
  };
}

/**
 * The queue of one event on this device (`scope` = event code): files as
 * Blobs, so sending resumes after the page is closed or reloaded. Falls back
 * to memory when IndexedDB cannot be opened.
 */
export function indexedDbQueueStorage(scope: string): QueueStorage {
  if (typeof indexedDB === 'undefined') return memoryQueueStorage();
  let db: Promise<IDBDatabase> | null = null;
  const open = (): Promise<IDBDatabase> => {
    db ??= new Promise((resolve, reject) => {
      const req = indexedDB.open(DB_NAME, 1);
      req.onupgradeneeded = () =>
        req.result.createObjectStore(STORE, { keyPath: 'id' });
      req.onsuccess = () => resolve(req.result);
      req.onerror = () => reject(req.error);
    });
    return db;
  };
  const store = async (mode: IDBTransactionMode) =>
    (await open()).transaction(STORE, mode).objectStore(STORE);
  const fallback = memoryQueueStorage();
  return {
    async all() {
      try {
        const values: unknown[] = await request(
          (await store('readonly')).getAll(),
        );
        return values.filter((v) => isRecord(v, scope));
      } catch {
        return fallback.all();
      }
    },
    async put(record) {
      try {
        await request((await store('readwrite')).put({ ...record, scope }));
      } catch {
        await fallback.put(record);
      }
    },
    async remove(id) {
      try {
        await request((await store('readwrite')).delete(id));
      } catch {
        await fallback.remove(id);
      }
    },
  };
}
