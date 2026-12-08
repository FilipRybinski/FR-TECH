/**
 * Modules of the panel (DASHBOARD-AND-PHOTO-DROP § 1). The key is the one the
 * backend uses in `deniedModules` (Identity `ModuleKeys`) and in the saved
 * dashboard layout.
 */
export type ModuleKey = 'dashboard' | 'photo-drop' | 'admin';

/** Modules an administrator can take away from one user (Identity `ModuleKeys.All`). */
export const DENIABLE_MODULES: readonly ModuleKey[] = [
  'dashboard',
  'photo-drop',
];

/** A module that can be pinned to the dashboard as a tile (Identity `ModuleKeys.Tiles`). */
export type TileModuleKey = 'photo-drop' | 'admin';
