/** A scriptable XMLHttpRequest: the test decides progress and the answer. */
export class FakeXhr {
  static last: FakeXhr | null = null;
  readonly upload = new EventTarget();
  private readonly events = new EventTarget();
  method = '';
  url = '';
  withCredentials = false;
  readonly headers: Record<string, string> = {};
  body: unknown = null;
  status = 0;
  responseText = '';
  private responseHeaders: Record<string, string> = {};

  constructor() {
    FakeXhr.last = this;
  }

  /** The request the code under test opened last. */
  static current(): FakeXhr {
    if (!FakeXhr.last) throw new Error('No XMLHttpRequest was opened.');
    return FakeXhr.last;
  }

  open(method: string, url: string): void {
    this.method = method;
    this.url = url;
  }

  setRequestHeader(name: string, value: string): void {
    this.headers[name] = value;
  }

  addEventListener(type: string, listener: () => void): void {
    this.events.addEventListener(type, listener);
  }

  send(body: unknown): void {
    this.body = body;
  }

  getResponseHeader(name: string): string | null {
    return this.responseHeaders[name] ?? null;
  }

  progress(loaded: number): void {
    const event = new Event('progress');
    Object.defineProperty(event, 'loaded', { value: loaded });
    this.upload.dispatchEvent(event);
  }

  respond(
    status: number,
    text = '',
    headers: Record<string, string> = {},
  ): void {
    this.status = status;
    this.responseText = text;
    this.responseHeaders = headers;
    this.events.dispatchEvent(new Event('load'));
  }

  fail(): void {
    this.events.dispatchEvent(new Event('error'));
  }
}
