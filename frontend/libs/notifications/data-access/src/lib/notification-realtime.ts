import {
  DestroyRef,
  effect,
  inject,
  InjectionToken,
  makeEnvironmentProviders,
  type EnvironmentProviders,
  provideAppInitializer,
  Service,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';
import { AuthStore } from '@fr-tech/auth/data-access';
import {
  zNotificationDto,
  zNotificationStateChangedDto,
  zNotificationWithdrawnDto,
} from '@fr-tech/shared/util-api-contracts/notification/zod';
import { API_BASE_URL, apiUrl } from '@fr-tech/shared/util-config';
import { QueryClient } from '@tanstack/angular-query';

import { NotificationStore } from './notification-store';

/** The event stream interface used by the bell and its tests. */
export interface RealtimeConnection {
  on(method: string, handler: (payload: unknown) => void): void;
  onreconnected(handler: () => void): void;
  onclose(handler: (error?: Error) => void): void;
  start(): Promise<void>;
  stop(): Promise<void>;
}

/** Builds an SSE connection at the given URL. */
export type RealtimeConnectionFactory = (url: string) => RealtimeConnection;

export const REALTIME_CONNECTION_FACTORY: InjectionToken<RealtimeConnectionFactory> =
  new InjectionToken<RealtimeConnectionFactory>('REALTIME_CONNECTION_FACTORY', {
    providedIn: 'root',
    factory: () => (url) => {
      const listeners: ((stream: EventSource) => void)[] = [];
      let source: EventSource | null = null;
      let abortStart: (() => void) | undefined;
      let reconnected: (() => void) | undefined;
      let closed: (() => void) | undefined;
      return {
        on: (method, handler) => {
          const subscribe = (stream: EventSource) =>
            stream.addEventListener(method, (event) => {
              if (source !== stream || !(event instanceof MessageEvent)) return;
              let payload: unknown;
              try {
                payload = JSON.parse(event.data);
              } catch {
                return;
              }
              handler(payload);
            });
          listeners.push(subscribe);
          if (source) subscribe(source);
        },
        onreconnected: (handler) => (reconnected = handler),
        onclose: (handler) => (closed = handler),
        start: () => {
          const stream = new EventSource(url, { withCredentials: true });
          source = stream;
          for (const subscribe of listeners) subscribe(stream);

          return new Promise<void>((resolve, reject) => {
            let opened = false;
            abortStart = () => reject(new Error('Event stream stopped'));
            stream.onopen = () => {
              if (source !== stream) return;
              abortStart = undefined;
              if (opened) reconnected?.();
              else resolve();
              opened = true;
            };
            stream.onerror = () => {
              if (source !== stream) return;
              // After a successful open, EventSource reconnects on transient failures.
              if (opened && stream.readyState !== EventSource.CLOSED) return;
              stream.close();
              source = null;
              abortStart = undefined;
              if (opened) closed?.();
              else reject(new Error('Event stream unavailable'));
            };
          });
        },
        stop: () => {
          source?.close();
          source = null;
          abortStart?.();
          abortStart = undefined;
          return Promise.resolve();
        },
      };
    },
  });

/** Waits between attempts to connect when the stream is unavailable. */
const RECONNECT_DELAYS_MS: readonly number[] = [2_000, 5_000, 10_000, 30_000];

/** SSE path (Notification service through the Gateway). */
const STREAM_PATH = 'Notification/hub';

/**
 * Live bell (SSE `/Notification/hub`, signed-in users only): new notifications, changes
 * made on the user's other tabs and withdrawn announcements reach the bell
 * without a refresh. One connection, rebuilt on sign-in, sign-out, session
 * renewal (the 15-minute cookie changed) and change of language (`?lang=`,
 * the stream sends translated labels). When the stream is not
 * reachable the bell keeps working over HTTP and the client retries.
 */
@Service()
export class NotificationRealtime {
  private readonly auth = inject(AuthStore);
  private readonly store = inject(NotificationStore);
  private readonly queryClient = inject(QueryClient);
  private readonly createConnection = inject(REALTIME_CONNECTION_FACTORY);
  private readonly baseUrl = inject(API_BASE_URL);
  private readonly language = toSignal(inject(TranslocoService).langChanges$);

  private connection: RealtimeConnection | null = null;
  /** Bumped on every rebuild: callbacks of an old connection do nothing. */
  private generation = 0;
  private attempt = 0;
  private retryTimer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    effect(() => {
      // The session and language determine the stream's audience.
      if (this.auth.status() === 'unknown') return;
      this.auth.isAuthenticated();
      this.auth.renewals();
      const language = this.language() ?? 'pl';
      untracked(() => this.rebuild(language));
    });
    inject(DestroyRef).onDestroy(() => void this.disconnect());
  }

  private rebuild(language: string): void {
    const disconnected = this.disconnect();
    const generation = this.generation;
    void disconnected.then(() => {
      if (generation !== this.generation) return;
      // A guest has no bell and no stream (design M1: public pages show none).
      if (!this.auth.isAuthenticated()) return;
      const url = `${apiUrl(this.baseUrl, STREAM_PATH)}?lang=${encodeURIComponent(language)}`;
      const connection = this.createConnection(url);
      this.connection = connection;
      this.attempt = 0;
      this.listen(connection, generation);
      void this.connect(connection, generation);
    });
  }

  private listen(connection: RealtimeConnection, generation: number): void {
    const current = () => generation === this.generation;
    connection.on('notificationCreated', (payload) => {
      const parsed = zNotificationDto.safeParse(payload);
      if (current() && parsed.success) this.store.applyCreated(parsed.data);
    });
    connection.on('notificationStateChanged', (payload) => {
      const parsed = zNotificationStateChangedDto.safeParse(payload);
      if (current() && parsed.success) this.store.applyStateChange(parsed.data);
    });
    connection.on('notificationWithdrawn', (payload) => {
      const parsed = zNotificationWithdrawnDto.safeParse(payload);
      if (current() && parsed.success)
        this.store.applyWithdrawn(parsed.data.id);
    });
    // Events sent while the connection was down are lost: load the bell again.
    connection.onreconnected(() => {
      if (current()) this.reload();
    });
    // EventSource closed permanently: start over with the slower retries.
    connection.onclose(() => {
      if (current()) this.scheduleRetry(connection, generation);
    });
  }

  private async connect(
    connection: RealtimeConnection,
    generation: number,
  ): Promise<void> {
    try {
      await connection.start();
      if (generation !== this.generation) return;
      if (this.attempt > 0) this.reload();
      this.attempt = 0;
    } catch {
      if (generation === this.generation)
        this.scheduleRetry(connection, generation);
    }
  }

  private scheduleRetry(
    connection: RealtimeConnection,
    generation: number,
  ): void {
    clearTimeout(this.retryTimer);
    const delay =
      RECONNECT_DELAYS_MS[
        Math.min(this.attempt, RECONNECT_DELAYS_MS.length - 1)
      ];
    this.attempt++;
    this.retryTimer = setTimeout(() => {
      if (generation === this.generation)
        void this.connect(connection, generation);
    }, delay);
  }

  private reload(): void {
    void this.queryClient.invalidateQueries({ queryKey: ['notifications'] });
  }

  private async disconnect(): Promise<void> {
    this.generation++;
    clearTimeout(this.retryTimer);
    const connection = this.connection;
    this.connection = null;
    if (connection) {
      try {
        await connection.stop();
      } catch {
        // Already gone.
      }
    }
  }
}

/** Starts the live bell with the application (browser only; last in app.config). */
export function provideNotificationRealtime(): EnvironmentProviders {
  return makeEnvironmentProviders([
    // An app initializer (not an environment one): it must run after the
    // preferences store applied the theme and language.
    provideAppInitializer(() => {
      inject(NotificationRealtime);
    }),
  ]);
}
