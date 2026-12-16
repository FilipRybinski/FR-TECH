import {
  ReadableStream,
  TransformStream,
  WritableStream,
} from 'node:stream/web';

import '@angular/compiler';
import '@analogjs/vitest-angular/setup-snapshots';
import { setupTestBed } from '@analogjs/vitest-angular/setup-testbed';

for (const [name, implementation] of Object.entries({
  ReadableStream,
  TransformStream,
  WritableStream,
})) {
  if (!Reflect.has(globalThis, name)) vi.stubGlobal(name, implementation);
}

setupTestBed();

// Tests run as a Polish browser (the app picks the language from the browser).
Object.defineProperty(navigator, 'languages', {
  get: () => ['pl-PL'],
  configurable: true,
});
Object.defineProperty(navigator, 'language', {
  get: () => 'pl-PL',
  configurable: true,
});
