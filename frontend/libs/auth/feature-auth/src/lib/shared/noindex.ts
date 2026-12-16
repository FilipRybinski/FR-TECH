import { DestroyRef, inject } from '@angular/core';
import { Meta } from '@angular/platform-browser';

/** A personal e-mail link page: keeps it out of search results while it is shown. Call in an injection context. */
export function keepOutOfSearch(): void {
  const meta = inject(Meta);
  meta.updateTag({ name: 'robots', content: 'noindex' });
  inject(DestroyRef).onDestroy(() => meta.removeTag('name="robots"'));
}
