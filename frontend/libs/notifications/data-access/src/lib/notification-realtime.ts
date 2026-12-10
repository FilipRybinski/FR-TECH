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
import type { HubConnection } from '@microsoft/signalr';
import { AuthStore } from '@myapp/auth/data-access';
import {
  zNotificationDto,
  zNotificationStateChangedDto,
  zNotificationWithdrawnDto,
} from '@myapp/shared/util-api-contracts/notification/zod';
import { API_BASE_URL, apiUrl } from '@myapp/shared/util-config';
import { QueryClient } from '@tanstack/angular-query';

import { NotificationStore } from './notification-store';

/** The part of a SignalR HubConnection this client uses (replaced in tests). */
export interface RealtimeConnection {
  on(method: string, handler: (payload: unknown) => void): void;
  onreconnected(handler: () => void): void;
  onclose(handler: (error?: Error) => void): void;
  start(): Promise<void>;
  stop(): Promise<void>;
}

/** Builds a connection to the hub at the given URL. */
export type RealtimeConnectionFactory = (url: string) => RealtimeConnection;

export const REALTIME_CONNECTION_FACTORY: InjectionToken<RealtimeConnectionFactory> =
  new InjectionToken<RealtimeConnectionFactory>('REALTIME_CONNECTION_FACTORY', {
    providedIn: 'root',
    // SignalR (~77 kB) is loaded on the first start, so it stays out of the
    // initial bundle; handlers registered before that are applied on build.
    factory: () => (url) => {
      const handlers: ((connection: HubConnection) => void)[] = [];
      let connection: HubConnection | null = null;
      const register = (apply: (connection: HubConnection) => void): void => {
        if (connection) apply(connection);
        else handlers.push(apply);
      };
      return {
        on: (method, handler) => register((c) => c.on(method, handler)),
        onreconnected: (handler) => register((c) => c.onreconnected(handler)),
        onclose: (handler) => register((c) => c.onclose(handler)),
        start: async () => {
          if (!connection) {
            const signalr = await import('@microsoft/signalr');
            connection = new signalr.HubConnectionBuilder()
              .withUrl(url, { withCredentials: true })
              .withAutomaticReconnect()
              .configureLogging(signalr.LogLevel.None)
              .build();
            for (const apply of handlers.splice(0)) apply(connection);
          }
          return connection.start();
        },
        stop: () =>
          !connection || connection.state === 'Disconnected'
            ? Promise.resolve()
            : connection.stop(),
      };
    },
  });

/** Waits between attempts to connect when the hub is not reachable. */
const RECONNECT_DELAYS_MS: readonly number[] = [2_000, 5_000, 10_000, 30_000];

/** Hub path (Notification service through the Gateway). */
const HUB_PATH = 'Notification/hub';

/**
 * Live bell (HANDOFF: SignalR `/Notification/hub`): new notifications, changes
 * made on the user's other tabs and withdrawn announcements reach the bell
 * without a refresh. One connection, rebuilt on sign-in, sign-out, session
 * renewal (the 15-minute cookie changed) and change of language (`?lang=`,
 * the hub sends translated labels). When the hub is not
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
      // Who is connected and in which language decides the hub groups.
      if (this.auth.status() === 'unknown') return;
      this.auth.isAuthenticated();
      this.auth.renewals();
      const language = this.language() ?? 'pl';
      untracked(() => this.rebuild(language));
    });
    inject(DestroyRef).onDestroy(() => void this.disconnect());
  }

  private rebuild(language: string): void {
    void this.disconnect().then(() => {
      const generation = this.generation;
      const url = `${apiUrl(this.baseUrl, HUB_PATH)}?lang=${encodeURIComponent(language)}`;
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
    // Automatic reconnection gave up: start over with the slower retries.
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
