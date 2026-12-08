import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { BreakpointObserver } from '@angular/cdk/layout';
import { DOCUMENT } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Meta } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import { DecimalPipe } from '@angular/common';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  CloudUpload,
  guestErrorDetails,
  PhotoDropPublicApi,
} from '@myapp/photo-drop/data-access';
import { Qr } from '@myapp/photo-drop/ui';
import {
  checkFile,
  fileType,
  formatBytes,
  indexedDbQueueStorage,
  memoryQueueStorage,
  type UploadItem,
  UploadQueue,
} from '@myapp/photo-drop/util-upload';
import { LanguageToggle, Logo, ThemeToggle } from '@myapp/shared/ui';
import { apiErrorCode } from '@myapp/shared/util-config';
import { APP_PATHS } from '@myapp/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import { deviceId } from '../device-id';
import type { GuestKey } from '../guest-keys';
import { guestTransport } from '../guest-transport';
import { PinEntry } from '../pin/pin-entry';
import type { GuestEventDto } from '@myapp/shared/util-api-contracts/photodrop/types';

type PageState =
  'loading' | 'ready' | 'invalid' | 'closed' | 'unavailable' | 'busy';
type Phase = 'start' | 'upload' | 'done';

/** Backend codes with their own text under a file. */
const FILE_ERRORS = new Map<string, GuestKey>([
  ['FILE_TOO_LARGE', 'guest.errors.FILE_TOO_LARGE'],
  ['FILE_TYPE_NOT_ALLOWED', 'guest.errors.FILE_TYPE_NOT_ALLOWED'],
  ['DEVICE_LIMIT_REACHED', 'guest.errors.DEVICE_LIMIT_REACHED'],
  ['GUEST_NAME_REQUIRED', 'guest.errors.GUEST_NAME_REQUIRED'],
  ['PIN_REQUIRED', 'guest.errors.PIN_REQUIRED'],
  ['UPLOAD_REJECTED', 'guest.errors.UPLOAD_REJECTED'],
  ['UPLOAD_NOT_FOUND', 'guest.errors.UPLOAD_NOT_FOUND'],
  ['EVENT_CLOSED', 'guest.errors.EVENT_CLOSED'],
  ['STORAGE_UNAVAILABLE', 'guest.errors.STORAGE_UNAVAILABLE'],
  ['NETWORK', 'guest.errors.NETWORK'],
]);

const STATUS_KEYS: Readonly<Record<UploadItem['status'], GuestKey | null>> = {
  done: 'guest.upload.status.done',
  queued: 'guest.upload.status.queued',
  waiting: 'guest.upload.status.waiting',
  failed: 'guest.upload.status.failed',
  uploading: null,
};

const PIN_STORAGE = 'fr-photodrop-pin:';

interface InstallPrompt {
  prompt: () => Promise<unknown>;
}

function isInstallPrompt(event: Event): event is Event & InstallPrompt {
  return 'prompt' in event && typeof event.prompt === 'function';
}

/** "JPG, PNG, HEIC, WebP" from the accepted MIME types. */
function typeNames(accept: readonly string[]): string {
  const names = accept.map((mime) => {
    const sub = mime.split('/')[1] ?? mime;
    if (sub === '*') return mime.startsWith('video') ? 'MP4, MOV' : 'JPG, PNG';
    if (sub === 'jpeg') return 'JPG';
    if (sub === 'quicktime') return 'MOV';
    if (sub === 'webp') return 'WebP';
    return sub.toUpperCase();
  });
  return [...new Set(names)].join(', ');
}

/** The same file with a MIME type from its extension when the picker gave none. */
function withType(file: File): File {
  const type = fileType(file);
  return type === file.type
    ? file
    : new File([file], file.name, { type, lastModified: file.lastModified });
}

/** A note above the list: a file skipped before sending. */
interface FileNote {
  key: GuestKey;
  params: Record<string, string | number>;
}

/**
 * /e/:code (`Guest*`, DASHBOARD-AND-PHOTO-DROP § 3.2): the anonymous page where
 * guests add photos. No app navbar and no bell (D8), `noindex`. Files are
 * kept only on this device (IndexedDB) until they reach the organizer's cloud.
 */
@Component({
  selector: 'app-guest-page',
  imports: [
    ZardSkeletonComponent,
    RouterLink,
    DecimalPipe,
    TranslocoDirective,
    ZardButtonComponent,
    Logo,
    ThemeToggle,
    LanguageToggle,
    Qr,
    PinEntry,
  ],
  templateUrl: './guest-page.html',
  host: { class: 'flex min-h-dvh flex-col bg-background text-foreground' },
})
export class GuestPage {
  private readonly api = inject(PhotoDropPublicApi);
  private readonly cloud = inject(CloudUpload);
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  readonly code = input.required<string>();

  protected readonly state = signal<PageState>('loading');
  protected readonly phase = signal<Phase>('start');
  protected readonly event = signal<GuestEventDto | null>(null);
  protected readonly eventName = signal<string | null>(null);
  protected readonly pinToken = signal<string | null>(null);
  protected readonly pinBusy = signal(false);
  protected readonly pinError = signal<string | null>(null);
  protected readonly guestName = signal('');
  protected readonly nameMissing = signal(false);
  protected readonly items = signal<readonly UploadItem[]>([]);
  protected readonly notes = signal<FileNote[]>([]);
  protected readonly uploadedCount = signal(0);
  protected readonly remaining = signal<number | null>(null);
  protected readonly online = signal(
    typeof navigator === 'undefined' ? true : navigator.onLine,
  );
  protected readonly dragging = signal(false);
  private readonly installPrompt = signal<InstallPrompt | null>(null);

  protected readonly desktop = toSignal(
    inject(BreakpointObserver).observe('(min-width: 640px)'),
    {
      initialValue: { matches: false, breakpoints: {} },
    },
  );
  protected readonly registerPath = APP_PATHS.register;
  protected readonly termsPath = APP_PATHS.terms;

  private readonly device = deviceId();
  private queue: UploadQueue | null = null;
  private wakeLock: WakeLockSentinel | null = null;

  protected readonly needsPin = computed(
    () => (this.event()?.requiresPin ?? false) && !this.pinToken(),
  );
  protected readonly done = computed(
    () => this.items().filter((i) => i.status === 'done').length,
  );
  protected readonly total = computed(() => this.items().length);
  protected readonly busyQueue = computed(() =>
    this.items().some(
      (i) =>
        i.status === 'queued' ||
        i.status === 'uploading' ||
        i.status === 'waiting',
    ),
  );
  protected readonly percent = computed(() => {
    const items = this.items();
    const size = items.reduce((sum, i) => sum + i.size, 0);
    const sent = items.reduce((sum, i) => sum + Math.min(i.sent, i.size), 0);
    return size === 0 ? 0 : Math.round((sent / size) * 100);
  });
  protected readonly limitReached = computed(() => this.remaining() === 0);
  protected readonly qrValue = computed(
    () => `${this.document.location?.origin ?? ''}/e/${this.code()}`,
  );
  protected readonly accept = computed(() =>
    (this.event()?.limits.accept ?? []).join(','),
  );
  protected readonly canInstall = computed(() => this.installPrompt() !== null);
  protected readonly ios = /iPad|iPhone|iPod/.test(
    typeof navigator === 'undefined' ? '' : navigator.userAgent,
  );
  protected readonly standalone =
    typeof globalThis.matchMedia === 'function' &&
    globalThis.matchMedia('(display-mode: standalone)').matches;

  constructor() {
    const meta = inject(Meta);
    meta.updateTag({ name: 'robots', content: 'noindex, nofollow' });
    this.destroyRef.onDestroy(() => {
      meta.removeTag('name="robots"');
      this.queue?.destroy();
      void this.wakeLock?.release().catch(() => undefined);
    });

    afterNextRender(() => {
      this.pinToken.set(this.readPin());
      void this.load();
      const view = this.document.defaultView;
      if (!view) return;
      const online = () => {
        this.online.set(true);
        this.queue?.setOnline(true);
      };
      const offline = () => {
        this.online.set(false);
        this.queue?.setOnline(false);
      };
      const install = (event: Event) => {
        if (!isInstallPrompt(event)) return;
        event.preventDefault();
        this.installPrompt.set(event);
      };
      // Back from another app or a locked screen: phones release the wake
      // lock and may have killed the request, so lock again and resume.
      const visible = () => {
        if (this.document.visibilityState !== 'visible') return;
        if (this.busyQueue()) void this.lockScreen();
        const isOnline = view.navigator.onLine;
        this.online.set(isOnline);
        this.queue?.setOnline(isOnline);
      };
      view.addEventListener('online', online);
      view.addEventListener('offline', offline);
      view.addEventListener('beforeinstallprompt', install);
      this.document.addEventListener('visibilitychange', visible);
      this.destroyRef.onDestroy(() => {
        view.removeEventListener('online', online);
        view.removeEventListener('offline', offline);
        view.removeEventListener('beforeinstallprompt', install);
        this.document.removeEventListener('visibilitychange', visible);
      });
    });

    // Keep the screen on while sending (phones stop the page when it sleeps).
    effect(() => {
      if (this.busyQueue()) void this.lockScreen();
      else void this.unlockScreen();
    });
  }

  // ---- loading

  protected async load(): Promise<void> {
    this.state.set('loading');
    try {
      const event = await this.api.event(this.code());
      this.event.set(event);
      this.state.set('ready');
      this.startQueue();
      void this.refreshDevice();
    } catch (error) {
      this.eventName.set(guestErrorDetails(error).eventName ?? null);
      this.state.set(this.stateFor(error));
    }
  }

  private stateFor(error: unknown): PageState {
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    if (status === 404) return 'invalid';
    if (status === 410) return 'closed';
    if (status === 429) return 'busy';
    return 'unavailable';
  }

  private async refreshDevice(): Promise<void> {
    try {
      const status = await this.api.device(this.code(), this.device);
      this.uploadedCount.set(status.uploadedCount);
      this.remaining.set(status.remaining);
    } catch {
      // The counter is only a hint; the server enforces the limit.
    }
  }

  private startQueue(): void {
    if (this.queue) return;
    const storage =
      typeof indexedDB === 'undefined'
        ? memoryQueueStorage()
        : indexedDbQueueStorage(this.code());
    this.queue = new UploadQueue({
      storage,
      transport: guestTransport({
        code: this.code(),
        deviceId: this.device,
        api: this.api,
        cloud: this.cloud,
        pinToken: () => this.pinToken(),
        eventError: (code) => {
          if (code === 'EVENT_CLOSED') this.state.set('closed');
          if (code === 'EVENT_NOT_FOUND') this.state.set('invalid');
        },
      }),
      changed: (items) => {
        this.items.set(items);
        if (items.length > 0 && this.phase() === 'start')
          this.phase.set('upload');
      },
      completed: (counts) => {
        this.uploadedCount.set(counts.uploadedCount);
        this.remaining.set(counts.remaining);
      },
    });
    this.queue.setOnline(this.online());
    void this.queue.restore();
  }

  // ---- PIN

  protected async submitPin(pin: string): Promise<void> {
    this.pinBusy.set(true);
    this.pinError.set(null);
    try {
      const token = await this.api.pin(this.code(), pin, this.device);
      this.pinToken.set(token);
      this.savePin(token);
    } catch (error) {
      this.pinError.set(this.pinMessage(error));
    } finally {
      this.pinBusy.set(false);
    }
  }

  private pinMessage(error: unknown): string {
    const t = (key: GuestKey, params?: Record<string, string | number>) =>
      this.transloco.translate(key, params);
    if (error instanceof HttpErrorResponse && error.status === 429) {
      const seconds = Number(error.headers.get('Retry-After') ?? '900');
      return t('guest.pin.locked', {
        minutes: Math.max(1, Math.ceil(seconds / 60)),
      });
    }
    if (apiErrorCode(error) === 'INVALID_PIN') {
      const left = guestErrorDetails(error).attemptsLeft;
      return left === undefined
        ? t('guest.pin.invalidNoCount')
        : t('guest.pin.invalid', { count: left });
    }
    return t('guest.errors.unknown');
  }

  private readPin(): string | null {
    try {
      return sessionStorage.getItem(PIN_STORAGE + this.code());
    } catch {
      return null;
    }
  }

  private savePin(token: string): void {
    try {
      sessionStorage.setItem(PIN_STORAGE + this.code(), token);
    } catch {
      // Kept for this visit only.
    }
  }

  // ---- files

  protected nameValue(event: Event): void {
    const target = event.target;
    if (target instanceof HTMLInputElement) {
      this.guestName.set(target.value);
      if (target.value.trim()) this.nameMissing.set(false);
    }
  }

  protected picked(event: Event): void {
    const target = event.target;
    if (!(target instanceof HTMLInputElement) || !target.files) return;
    void this.addFiles([...target.files]);
    target.value = '';
  }

  protected dragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  protected dropped(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    const files = event.dataTransfer?.files;
    if (files) void this.addFiles([...files]);
  }

  protected async addFiles(files: File[]): Promise<void> {
    const event = this.event();
    if (!event || !this.queue || files.length === 0) return;
    const name = this.guestName().trim();
    if (event.guestNameMode === 'required' && !name) {
      this.nameMissing.set(true);
      return;
    }
    const notes: FileNote[] = [];
    const accepted: File[] = [];
    for (const picked of files) {
      const file = withType(picked);
      const problem = checkFile(file, event.limits);
      if (problem === 'size') {
        const video = file.type.startsWith('video/');
        const limit = video
          ? (event.limits.maxVideoBytes ?? 0)
          : event.limits.maxPhotoBytes;
        notes.push({
          key: 'guest.upload.tooLargeText',
          params: { name: file.name, limit: this.bytes(limit) },
        });
      } else if (problem === 'type') {
        notes.push({
          key: 'guest.upload.badType',
          params: { name: file.name },
        });
      } else {
        accepted.push(file);
      }
    }
    const remaining = this.remaining();
    if (remaining !== null) {
      const waiting = this.items().filter(
        (i) => i.status !== 'done' && i.status !== 'failed',
      ).length;
      const room = Math.max(0, remaining - waiting);
      if (accepted.length > room) {
        accepted.splice(room);
        notes.push({ key: 'guest.upload.overLimit', params: { count: room } });
      }
    }
    this.notes.set(notes);
    if (accepted.length === 0) return;
    this.phase.set('upload');
    await this.queue.add(
      accepted,
      event.guestNameMode === 'none' ? null : name || null,
    );
  }

  protected retry(id: string): void {
    this.queue?.retry(id);
  }

  protected remove(id: string): void {
    void this.queue?.remove(id);
  }

  protected showSummary(): void {
    this.phase.set('done');
  }

  /** "Dodaj kolejne zdjęcia": the sent files leave the list. */
  protected addMore(): void {
    for (const item of this.items()) {
      if (item.status === 'done') void this.queue?.remove(item.id);
    }
    this.notes.set([]);
    this.phase.set('start');
  }

  protected async install(): Promise<void> {
    const prompt = this.installPrompt();
    if (!prompt) return;
    await prompt.prompt().catch(() => undefined);
    this.installPrompt.set(null);
  }

  // ---- view helpers

  protected bytes(n: number): string {
    return formatBytes(
      n,
      this.transloco.getActiveLang() === 'en' ? 'en-GB' : 'pl-PL',
    );
  }

  protected types(): string {
    return typeNames(this.event()?.limits.accept ?? []);
  }

  protected date(value: string | null): string | null {
    if (!value) return null;
    const [y, m, d] = value.split('-').map(Number);
    if (!y || !m || !d) return null;
    const locale = this.transloco.getActiveLang() === 'en' ? 'en-GB' : 'pl-PL';
    return new Intl.DateTimeFormat(locale, {
      weekday: 'short',
      day: 'numeric',
      month: 'long',
      year: 'numeric',
    }).format(new Date(y, m - 1, d));
  }

  protected coverUrl(): string {
    return this.api.coverUrl(this.code());
  }

  protected statusKey(item: UploadItem): GuestKey | null {
    return STATUS_KEYS[item.status];
  }

  protected errorKey(item: UploadItem): GuestKey {
    return FILE_ERRORS.get(item.error ?? '') ?? 'guest.errors.unknown';
  }

  private async lockScreen(): Promise<void> {
    if (
      this.wakeLock ||
      typeof navigator === 'undefined' ||
      !('wakeLock' in navigator)
    )
      return;
    try {
      this.wakeLock = await navigator.wakeLock.request('screen');
      this.wakeLock.addEventListener('release', () => (this.wakeLock = null));
    } catch {
      // Not allowed (battery saver, hidden tab): sending goes on anyway.
    }
  }

  private async unlockScreen(): Promise<void> {
    const lock = this.wakeLock;
    this.wakeLock = null;
    await lock?.release().catch(() => undefined);
  }
}
