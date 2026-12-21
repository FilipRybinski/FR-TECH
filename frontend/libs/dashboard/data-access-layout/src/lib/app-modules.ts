import { computed, inject, type Signal } from '@angular/core';
import { ADMIN_PATHS } from '@fr-tech/admin/data-access';
import { AuthStore } from '@fr-tech/auth/data-access';
import {
  type FeatureFlag,
  FeatureFlags,
} from '@fr-tech/shared/data-access-feature-flags';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, type TileModuleKey } from '@fr-tech/shared/util-models';

/**
 * A module of the panel (docs/ARCHITECTURE.md § 4): one source for the sidebar,
 * the dashboard tiles, the guards and the admin panel. Pulpit and Preferencje
 * are not modules (they cannot be pinned).
 */
export interface AppModuleDef {
  /** Key in `deniedModules` and in the saved dashboard layout. */
  key: TileModuleKey;
  path: string;
  /** Lucide icon name. */
  icon: string;
  label: CommonKey;
  description: CommonKey;
  flag: FeatureFlag;
  /** Only for the team (role Administrator). */
  staff: boolean;
  /** Illustration of the tile (`<app-module-art kind>`). */
  art: 'photo' | 'admin';
}

const APP_MODULES: readonly AppModuleDef[] = [
  {
    key: 'photo-drop',
    path: APP_PATHS.photoDrop,
    icon: 'lucideCamera',
    label: 'modules.photoDrop.label',
    description: 'modules.photoDrop.description',
    flag: 'photoDrop',
    staff: false,
    art: 'photo',
  },
  {
    key: 'admin',
    path: ADMIN_PATHS.home,
    icon: 'lucideShieldCheck',
    label: 'modules.admin.label',
    description: 'modules.admin.description',
    flag: 'management',
    staff: true,
    art: 'admin',
  },
];

export function findAppModule(key: string): AppModuleDef | undefined {
  return APP_MODULES.find((module) => module.key === key);
}

/**
 * Modules this user can open now: flag on, not taken away by an
 * administrator (`deniedModules`), the role for team modules.
 */
export function injectAvailableModules(): Signal<readonly AppModuleDef[]> {
  const auth = inject(AuthStore);
  const flags = inject(FeatureFlags);
  const enabled = {
    photoDrop: flags.enabled('photoDrop'),
    management: flags.enabled('management'),
    dashboard: flags.enabled('dashboard'),
  };
  return computed(() => {
    const denied = auth.deniedModules();
    return APP_MODULES.filter(
      (module) =>
        enabled[module.flag]() &&
        !denied.includes(module.key) &&
        (!module.staff || auth.isAdmin()),
    );
  });
}
