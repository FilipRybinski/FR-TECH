import { TestBed } from '@angular/core/testing';

import { REALTIME_CONNECTION_FACTORY } from './notification-realtime';

class TestEventSource extends EventTarget {
  static readonly CLOSED = 2;
  static readonly instances: TestEventSource[] = [];

  onopen: (() => void) | null = null;
  onerror: (() => void) | null = null;
  readyState = 0;
  readonly close = vi.fn(() => {
    this.readyState = TestEventSource.CLOSED;
  });

  constructor(
    readonly url: string,
    readonly options: EventSourceInit,
  ) {
    super();
    TestEventSource.instances.push(this);
  }
}

describe('REALTIME_CONNECTION_FACTORY', () => {
  beforeEach(() => {
    TestEventSource.instances.length = 0;
    vi.stubGlobal('EventSource', TestEventSource);
  });

  afterEach(() => vi.unstubAllGlobals());

  it('opens a credentialed stream and passes only valid JSON to listeners', async () => {
    const connection = TestBed.inject(REALTIME_CONNECTION_FACTORY)('/hub');
    const handler = vi.fn();
    connection.on('notificationCreated', handler);

    expect(TestEventSource.instances).toHaveLength(0);
    const started = connection.start();
    const [stream] = TestEventSource.instances;
    stream.onopen?.();
    await started;

    expect(stream.url).toBe('/hub');
    expect(stream.options.withCredentials).toBe(true);
    stream.dispatchEvent(
      new MessageEvent('notificationCreated', { data: '{"id":"123"}' }),
    );
    stream.dispatchEvent(
      new MessageEvent('notificationCreated', { data: 'invalid' }),
    );
    expect(handler).toHaveBeenCalledExactlyOnceWith({ id: '123' });
  });

  it('reports reconnection and handles a terminal close', async () => {
    const connection = TestBed.inject(REALTIME_CONNECTION_FACTORY)('/hub');
    const reconnected = vi.fn();
    const closed = vi.fn();
    connection.onreconnected(reconnected);
    connection.onclose(closed);
    const started = connection.start();
    const [stream] = TestEventSource.instances;
    stream.onopen?.();
    await started;

    stream.onerror?.();
    expect(closed).not.toHaveBeenCalled();
    stream.onopen?.();
    expect(reconnected).toHaveBeenCalledOnce();

    stream.readyState = TestEventSource.CLOSED;
    stream.onerror?.();
    expect(closed).toHaveBeenCalledOnce();
  });

  it('closes the stream and settles start if stopped before opening', async () => {
    const connection = TestBed.inject(REALTIME_CONNECTION_FACTORY)('/hub');
    const started = connection.start();
    const [stream] = TestEventSource.instances;
    const rejected = expect(started).rejects.toThrow('Event stream stopped');
    await connection.stop();
    await rejected;
    expect(stream.close).toHaveBeenCalledOnce();
  });
});
