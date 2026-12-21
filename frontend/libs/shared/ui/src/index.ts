/*
 * Public API of @fr-tech/shared/ui: app-level setup, the FR-TECH brand and theme.
 * zard/ui components are imported per component through the @zard alias, e.g.
 *   import { ZardButtonComponent } from '@zard/components/button';
 * Add new ones with: npx zard-cli add <name>
 */
export { provideZard } from './lib/core/provider/providezard';
export * from './lib/services';
export * from './lib/utils';
export * from './lib/brand';
export * from './lib/theme';
export * from './lib/i18n';
export * from './lib/snackbar';
// Animation helpers are in @fr-tech/shared/ui/motion (src/motion.ts): kept out
// of this barrel, which the app loads at start, so Motion stays in lazy chunks.
export { provideMotion } from './lib/motion/motion-config';
export * from './lib/module-art/module-art';
export { AdminContact } from './lib/admin-contact/admin-contact';
export { CheckBox } from './lib/check-box/check-box';
export {
  SkeletonCards,
  SkeletonList,
  SkeletonPage,
  SkeletonTable,
} from './lib/loading/skeletons';
export { RouteProgress } from './lib/loading/route-progress';
