import { ViewportScroller } from '@angular/common';
import {
  type EnvironmentProviders,
  makeEnvironmentProviders,
} from '@angular/core';

import { MotionViewportScroller } from './motion-viewport-scroller';

/** Lazy smooth scrolling for router links. */
export function provideMotion(): EnvironmentProviders {
  return makeEnvironmentProviders([
    { provide: ViewportScroller, useClass: MotionViewportScroller },
  ]);
}
