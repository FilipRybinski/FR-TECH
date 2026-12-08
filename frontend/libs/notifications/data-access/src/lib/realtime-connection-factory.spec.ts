import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';

import { REALTIME_CONNECTION_FACTORY } from './notification-realtime';

const hub = vi.hoisted(() => ({
  on: vi.fn(),
  onreconnected: vi.fn(),
  onclose: vi.fn(),
  start: vi.fn(() => Promise.resolve()),
  stop: vi.fn(() => Promise.resolve()),
  state: 'Connected',
}));
const withUrl = vi.hoisted(() => vi.fn());

vi.mock('@microsoft/signalr', () => {
  class HubConnectionBuilder {
    withUrl(url: string, options: unknown): this {
      withUrl(url, options);
      return this;
    }
    withAutomaticReconnect(): this {
      return this;
    }
    configureLogging(): this {
      return this;
    }
    build(): typeof hub {
      return hub;
    }
  }
  return { HubConnectionBuilder, LogLevel: { None: 6 } };
});

describe('REALTIME_CONNECTION_FACTORY', () => {
  beforeEach(() => vi.clearAllMocks());

  it('builds the hub connection only on start and applies handlers registered before', async () => {
    const connection = TestBed.inject(REALTIME_CONNECTION_FACTORY)('/hub');
    const handler = vi.fn();
    connection.on('NotificationCreated', handler);
    connection.onclose(vi.fn());

    expect(withUrl).not.toHaveBeenCalled();

    await connection.start();

    expect(withUrl).toHaveBeenCalledWith('/hub', { withCredentials: true });
    expect(hub.on).toHaveBeenCalledWith('NotificationCreated', handler);
    expect(hub.onclose).toHaveBeenCalledOnce();
    expect(hub.start).toHaveBeenCalledOnce();
  });

  it('stops nothing before the first start', async () => {
    const connection = TestBed.inject(REALTIME_CONNECTION_FACTORY)('/hub');

    await connection.stop();

    expect(hub.stop).not.toHaveBeenCalled();
  });

  it('applies a handler registered after start directly', async () => {
    const connection = TestBed.inject(REALTIME_CONNECTION_FACTORY)('/hub');
    await connection.start();
    const reconnected = vi.fn();

    connection.onreconnected(reconnected);

    expect(hub.onreconnected).toHaveBeenCalledWith(reconnected);
  });
});
