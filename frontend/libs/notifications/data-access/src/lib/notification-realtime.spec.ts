import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { QueryClient } from '@tanstack/angular-query';

import {
  NotificationRealtime,
  REALTIME_CONNECTION_FACTORY,
  type RealtimeConnection,
} from './notification-realtime';
import { NotificationStore } from './notification-store';

class FakeConnection implements RealtimeConnection {
  readonly handlers = new Map<string, (payload: unknown) => void>();
  reconnected: (() => void) | null = null;
  closed: (() => void) | null = null;
  started = 0;
  stopped = false;
  failStart = false;

  constructor(readonly url: string) {}

  on(method: string, handler: (payload: unknown) => void): void {
    this.handlers.set(method, handler);
  }
  onreconnected(handler: () => void): void {
    this.reconnected = handler;
  }
  onclose(handler: () => void): void {
    this.closed = handler;
  }
  async start(): Promise<void> {
    this.started++;
    if (this.failStart) throw new Error('offline');
  }
  async stop(): Promise<void> {
    this.stopped = true;
  }
  emit(method: string, payload: unknown): void {
    this.handlers.get(method)?.(payload);
  }
}

const flush = async () => {
  for (let i = 0; i < 3; i++) await Promise.resolve();
};

function setup() {
  const status = signal<'unknown' | 'authenticated' | 'anonymous'>('unknown');
  const connections: FakeConnection[] = [];
  const store = {
    applyCreated: vi.fn(),
    applyStateChange: vi.fn(),
    applyWithdrawn: vi.fn(),
  };
  const queryClient = { invalidateQueries: vi.fn(async () => undefined) };
  let failNext = false;
  TestBed.configureTestingModule({
    providers: [
      provideI18nTesting(),
      {
        provide: AuthStore,
        useValue: {
          status,
          isAuthenticated: () => status() === 'authenticated',
          renewals: () => 0,
        },
      },
      { provide: NotificationStore, useValue: store },
      { provide: QueryClient, useValue: queryClient },
      {
        provide: REALTIME_CONNECTION_FACTORY,
        useValue: (url: string) => {
          const connection = new FakeConnection(url);
          connection.failStart = failNext;
          connections.push(connection);
          return connection;
        },
      },
    ],
  });
  TestBed.inject(NotificationRealtime);
  return {
    status,
    connections,
    store,
    queryClient,
    failNextStart: () => (failNext = true),
  };
}

describe('NotificationRealtime', () => {
  afterEach(() => vi.useRealTimers());

  it('connects once the session is known, with the language', async () => {
    const { status, connections } = setup();
    TestBed.tick();
    await flush();
    expect(connections).toHaveLength(0);

    status.set('anonymous');
    TestBed.tick();
    await flush();
    expect(connections).toHaveLength(0);

    status.set('authenticated');
    TestBed.tick();
    await flush();
    expect(connections).toHaveLength(1);
    expect(connections[0].url).toBe('/Notification/hub?lang=pl');
    expect(connections[0].started).toBe(1);
  });

  it('passes valid events to the bell and ignores malformed ones', async () => {
    const { status, connections, store } = setup();
    status.set('authenticated');
    TestBed.tick();
    await flush();
    const hub = connections[0];

    hub.emit('notificationWithdrawn', {
      id: '0d6a0c1e-0000-4000-8000-000000000001',
    });
    hub.emit('notificationWithdrawn', { nope: true });
    hub.emit('notificationStateChanged', {
      action: 'read',
      ids: ['0d6a0c1e-0000-4000-8000-000000000002'],
      unreadCount: 3,
    });
    expect(store.applyWithdrawn).toHaveBeenCalledTimes(1);
    expect(store.applyWithdrawn).toHaveBeenCalledWith(
      '0d6a0c1e-0000-4000-8000-000000000001',
    );
    expect(store.applyStateChange).toHaveBeenCalledWith({
      action: 'read',
      ids: ['0d6a0c1e-0000-4000-8000-000000000002'],
      unreadCount: 3,
    });
  });

  it('reconnects after sign-in and ignores the old connection', async () => {
    const { status, connections, store } = setup();
    status.set('authenticated');
    TestBed.tick();
    await flush();
    status.set('anonymous');
    TestBed.tick();
    await flush();
    status.set('authenticated');
    TestBed.tick();
    await flush();

    expect(connections).toHaveLength(2);
    expect(connections[0].stopped).toBe(true);
    connections[0].emit('notificationWithdrawn', { id: 'old' });
    expect(store.applyWithdrawn).not.toHaveBeenCalled();
  });

  it('only opens the latest stream when the session changes before opening', async () => {
    const { status, connections } = setup();
    status.set('authenticated');
    TestBed.tick();
    status.set('anonymous');
    TestBed.tick();
    status.set('authenticated');
    TestBed.tick();
    await flush();

    expect(connections).toHaveLength(1);
    expect(connections[0].started).toBe(1);
  });

  it('reloads the bell after a reconnection', async () => {
    const { status, connections, queryClient } = setup();
    status.set('authenticated');
    TestBed.tick();
    await flush();
    connections[0].reconnected?.();
    expect(queryClient.invalidateQueries).toHaveBeenCalledWith({
      queryKey: ['notifications'],
    });
  });

  it('retries when the hub is not reachable', async () => {
    vi.useFakeTimers();
    const { status, connections, failNextStart } = setup();
    failNextStart();
    status.set('authenticated');
    TestBed.tick();
    await flush();
    expect(connections[0].started).toBe(1);

    await vi.advanceTimersByTimeAsync(2_000);
    expect(connections[0].started).toBe(2);
  });
});
