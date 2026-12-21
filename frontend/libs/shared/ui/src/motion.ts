/*
 * @fr-tech/shared/ui/motion: Motion animation helpers for pages.
 * A separate entry point on purpose: everything reachable from the main
 * @fr-tech/shared/ui barrel lands in the initial bundle, and Motion
 * belongs only in the lazy chunks of the pages that animate.
 */
export { injectEnterAnimation } from './lib/motion/enter-animation';
export { injectScrollReveal } from './lib/motion/scroll-reveal';
