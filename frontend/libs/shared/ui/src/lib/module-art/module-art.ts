import { Component, input } from '@angular/core';

/** Illustrations of the panel (design `ModuleArt`): module tiles and the empty dashboard. */
export type ModuleArtKind = 'photo' | 'admin' | 'pulpit';

/**
 * Decorative module illustration (always `aria-hidden`), colored through theme
 * tokens so it follows light and dark mode. It fills its box (320 × 180 viewBox).
 */
@Component({
  selector: 'app-module-art',
  host: {
    class: 'block size-full overflow-hidden bg-accent',
    'aria-hidden': 'true',
  },
  templateUrl: './module-art.html',
})
export class ModuleArt {
  readonly kind = input.required<ModuleArtKind>();
}
