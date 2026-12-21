import { CHUNK_BYTES, PARALLEL_UPLOADS, retryDelay } from './upload-math';

/** Upload session given by the server (`UploadStartDto`). */
export interface UploadSession {
  uploadId: string;
  mode: 'direct' | 'proxy';
  /** Direct mode only: the session URL of the cloud. Never logged. */
  uploadUrl: string | null;
  headers: Record<string, string>;
  chunkSize: number;
}

/** Why a transport call failed: the queue decides what to do from it. */
export type UploadFailure =
  /** No connection or 5xx/429: wait and resume. */
  | { kind: 'retry' }
  /** The session expired or is unknown: start a new one from 0. */
  | { kind: 'session' }
  /** Final: shown on the file with "Spróbuj ponownie" (code from the backend). */
  | { kind: 'fatal'; code: string };

export class UploadError extends Error {
  constructor(readonly failure: UploadFailure) {
    super(failure.kind);
  }
}

/** The HTTP side, given by the guest page (Angular HttpClient + fetch). */
export interface UploadTransport {
  start(
    file: { name: string; type: string; size: number },
    guestName: string | null,
  ): Promise<UploadSession>;
  /**
   * Sends `[start, end)`; returns how many bytes the receiver has now.
   * `onProgress` gets the bytes of this chunk that already left the device.
   */
  put(
    session: UploadSession,
    chunk: Blob,
    start: number,
    end: number,
    total: number,
    onProgress?: (loaded: number) => void,
  ): Promise<number>;
  /** Bytes the receiver has (resume after an error). */
  query(session: UploadSession, total: number): Promise<number>;
  complete(
    session: UploadSession,
  ): Promise<{ uploadedCount: number; remaining: number | null }>;
  abort(session: UploadSession): Promise<void>;
}

/** What is kept on the device between visits (IndexedDB). */
export interface QueueRecord {
  id: string;
  file: Blob;
  name: string;
  type: string;
  size: number;
  guestName: string | null;
  session: UploadSession | null;
  sent: number;
  createdAt: number;
}

export interface QueueStorage {
  all(): Promise<QueueRecord[]>;
  put(record: QueueRecord): Promise<void>;
  remove(id: string): Promise<void>;
}

export type UploadItemStatus =
  'queued' | 'uploading' | 'waiting' | 'done' | 'failed';

/** One file of the list on the guest page. */
export interface UploadItem {
  id: string;
  name: string;
  type: string;
  size: number;
  sent: number;
  status: UploadItemStatus;
  /** Backend code of a failed file (`FILE_TOO_LARGE`, `UPLOAD_REJECTED`, …). */
  error: string | null;
  /** Local preview (`URL.createObjectURL`), released on remove. */
  preview: string | null;
}

export interface UploadQueueOptions {
  transport: UploadTransport;
  storage: QueueStorage;
  /** Every change of the list. */
  changed: (items: readonly UploadItem[]) => void;
  /** A file reached the cloud: the counter from the server replaces the local one. */
  completed?: (counts: {
    uploadedCount: number;
    remaining: number | null;
  }) => void;
  chunkBytes?: number;
  parallel?: number;
  wait?: (ms: number) => Promise<void>;
  createId?: () => string;
  preview?: (file: Blob) => string | null;
  releasePreview?: (url: string) => void;
}

interface Entry {
  item: UploadItem;
  record: QueueRecord;
}

const defaultWait = (ms: number) =>
  new Promise<void>((resolve) => setTimeout(resolve, ms));

/**
 * The guest upload queue (docs/ARCHITECTURE.md § 5): 2 files at a time, 8 MiB
 * chunks, retries 1–16 s, resume from the bytes the receiver has, waiting
 * while offline. Files stay only on the guest device (IndexedDB) and are
 * removed after `done` or "Usuń z listy".
 */
export class UploadQueue {
  private readonly entries: Entry[] = [];
  private readonly running = new Set<string>();
  private online = true;
  private destroyed = false;
  private readonly opts: Required<UploadQueueOptions>;

  constructor(options: UploadQueueOptions) {
    this.opts = {
      completed: () => undefined,
      chunkBytes: CHUNK_BYTES,
      parallel: PARALLEL_UPLOADS,
      wait: defaultWait,
      createId: () => crypto.randomUUID(),
      preview: (file) =>
        typeof URL.createObjectURL === 'function'
          ? URL.createObjectURL(file)
          : null,
      releasePreview: (url) => URL.revokeObjectURL(url),
      ...options,
    };
  }

  get items(): readonly UploadItem[] {
    return this.entries.map((e) => e.item);
  }

  /** True while any file is being sent or waits for its turn. */
  get busy(): boolean {
    return this.entries.some(
      (e) =>
        e.item.status === 'queued' ||
        e.item.status === 'uploading' ||
        e.item.status === 'waiting',
    );
  }

  /** Files left from the last visit (page closed during sending). */
  async restore(): Promise<void> {
    const records = await this.opts.storage.all();
    records.sort((a, b) => a.createdAt - b.createdAt);
    for (const record of records) {
      if (this.entries.some((e) => e.record.id === record.id)) continue;
      this.entries.push({ record, item: this.toItem(record, 'queued') });
    }
    this.emit();
    this.pump();
  }

  async add(files: readonly File[], guestName: string | null): Promise<void> {
    for (const file of files) {
      const record: QueueRecord = {
        id: this.opts.createId(),
        file,
        name: file.name,
        type: file.type,
        size: file.size,
        guestName,
        session: null,
        sent: 0,
        createdAt: Date.now(),
      };
      this.entries.push({ record, item: this.toItem(record, 'queued') });
      await this.save(record);
    }
    this.emit();
    this.pump();
  }

  /** After a new PIN: the files the old one stopped start again, the others stay as they are. */
  retryWhere(code: string): void {
    for (const entry of this.entries) {
      if (entry.item.status === 'failed' && entry.item.error === code)
        this.update(entry, { status: 'queued', error: null });
    }
    this.pump();
  }

  /** "Spróbuj ponownie" on a failed file. */
  retry(id: string): void {
    const entry = this.find(id);
    if (!entry || entry.item.status !== 'failed') return;
    this.update(entry, { status: 'queued', error: null });
    this.pump();
  }

  /** "Usuń z listy": also forgets the file on the device. */
  async remove(id: string): Promise<void> {
    const entry = this.find(id);
    if (!entry || entry.item.status === 'uploading') return;
    this.entries.splice(this.entries.indexOf(entry), 1);
    if (entry.item.preview) this.opts.releasePreview(entry.item.preview);
    await this.opts.storage.remove(id);
    if (entry.record.session && entry.item.status !== 'done') {
      void this.opts.transport
        .abort(entry.record.session)
        .catch(() => undefined);
    }
    this.emit();
  }

  /** `online` / `offline` events of the window. */
  setOnline(online: boolean): void {
    this.online = online;
    if (online) {
      for (const entry of this.entries) {
        if (
          entry.item.status === 'waiting' &&
          !this.running.has(entry.record.id)
        ) {
          this.update(entry, { status: 'queued' });
        }
      }
      this.pump();
    }
  }

  destroy(): void {
    this.destroyed = true;
    for (const entry of this.entries) {
      if (entry.item.preview) this.opts.releasePreview(entry.item.preview);
    }
  }

  private pump(): void {
    if (this.destroyed || !this.online) return;
    for (const entry of this.entries) {
      if (this.running.size >= this.opts.parallel) return;
      if (
        entry.item.status === 'queued' &&
        !this.running.has(entry.record.id)
      ) {
        this.running.add(entry.record.id);
        void this.run(entry).finally(() => {
          this.running.delete(entry.record.id);
          this.pump();
        });
      }
    }
  }

  private async run(entry: Entry): Promise<void> {
    const { transport } = this.opts;
    const { record } = entry;
    let attempt = 0;
    this.update(entry, { status: 'uploading' });
    while (!this.destroyed) {
      try {
        if (!record.session) {
          record.session = await transport.start(record, record.guestName);
          record.sent = 0;
          await this.save(record);
        } else if (attempt > 0) {
          record.sent = await transport.query(record.session, record.size);
        }
        const session = record.session;
        const chunkBytes = Math.min(
          this.opts.chunkBytes,
          session.chunkSize || this.opts.chunkBytes,
        );
        while (record.sent < record.size) {
          const from = record.sent;
          const end = Math.min(from + chunkBytes, record.size);
          record.sent = await transport.put(
            session,
            record.file.slice(from, end),
            from,
            end,
            record.size,
            // Live bytes on the list; only the receiver's answer is saved.
            (loaded) => this.progress(entry, Math.min(from + loaded, end)),
          );
          this.update(entry, { sent: record.sent });
          await this.save(record);
        }
        const counts = await transport.complete(session);
        this.update(entry, { status: 'done', sent: record.size });
        await this.opts.storage.remove(record.id);
        this.opts.completed(counts);
        return;
      } catch (error) {
        // Bytes shown live but not confirmed by the receiver go back.
        this.update(entry, { sent: record.sent });
        const failure: UploadFailure =
          error instanceof UploadError ? error.failure : { kind: 'retry' };
        if (failure.kind === 'fatal') {
          if (
            failure.code === 'UPLOAD_REJECTED' ||
            failure.code === 'UPLOAD_NOT_FOUND' ||
            failure.code === 'STORAGE_CHANGED'
          ) {
            record.session = null;
            record.sent = 0;
            await this.save(record);
          }
          this.update(entry, {
            status: 'failed',
            error: failure.code,
            sent: record.sent,
          });
          return;
        }
        if (failure.kind === 'session') {
          record.session = null;
          record.sent = 0;
          attempt = 0;
          continue;
        }
        if (!this.online) {
          this.update(entry, { status: 'waiting' });
          return;
        }
        attempt++;
        const delay = retryDelay(attempt);
        if (delay === null) {
          this.update(entry, { status: 'failed', error: 'NETWORK' });
          return;
        }
        await this.opts.wait(delay);
        if (!this.online) {
          this.update(entry, { status: 'waiting' });
          return;
        }
      }
    }
  }

  private toItem(record: QueueRecord, status: UploadItemStatus): UploadItem {
    return {
      id: record.id,
      name: record.name,
      type: record.type,
      size: record.size,
      sent: record.sent,
      status,
      error: null,
      preview: record.type.startsWith('image/')
        ? this.opts.preview(record.file)
        : null,
    };
  }

  /** Live progress of the running chunk (never below the confirmed bytes). */
  private progress(entry: Entry, sent: number): void {
    if (entry.item.status !== 'uploading' || sent <= entry.item.sent) return;
    this.update(entry, { sent });
  }

  private find(id: string): Entry | undefined {
    return this.entries.find((e) => e.record.id === id);
  }

  private update(entry: Entry, patch: Partial<UploadItem>): void {
    entry.item = { ...entry.item, ...patch };
    this.emit();
  }

  private async save(record: QueueRecord): Promise<void> {
    try {
      await this.opts.storage.put(record);
    } catch {
      // Private mode or no space: the queue still works for this visit.
    }
  }

  private emit(): void {
    if (!this.destroyed) this.opts.changed(this.items);
  }
}
