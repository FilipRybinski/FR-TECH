import { ChangeDetectionStrategy, Component, computed, input, ViewEncapsulation } from '@angular/core';

import type { ClassValue } from 'clsx';

import { mergeClasses } from '@zard/utils/merge-classes';

import { skeletonVariants } from './skeleton.variants';

@Component({
  selector: 'z-skeleton',
  template: `
    <div data-slot="skeleton" [class]="classes()"></div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: {
    // The space is reserved at once, the gray appears after 150 ms: no flash on a fast answer.
    class: 'block [animation:skeleton-reveal_1ms_linear_150ms_backwards]',
    // A placeholder carries no information; announcing it only adds noise.
    'aria-hidden': 'true',
  },
  exportAs: 'zSkeleton',
})
export class ZardSkeletonComponent {
  readonly class = input<ClassValue>('');

  protected readonly classes = computed(() => mergeClasses(skeletonVariants(), this.class()));
}
