import { HttpErrorResponse } from '@angular/common/http';
import { computed, DestroyRef, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import {
  patchState,
  signalStore,
  withComputed,
  withHooks,
  withMethods,
  withProps,
  withState,
} from '@ngrx/signals';
import { AuthStore } from '@fr-tech/auth/data-access';
import {
  deriveMobile,
  DESKTOP_COLUMNS,
  defaultAddSize,
  findSpot,
  fitsRows,
  type GridRect,
  type GridTile,
  MOBILE_COLUMNS,
  place,
} from '@fr-tech/dashboard/util-grid';
import { functionalStorageAllowed, SnackbarStore } from '@fr-tech/shared/state';
import { apiErrorCode } from '@fr-tech/shared/util-config';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import type { TileModuleKey } from '@fr-tech/shared/util-models';

import { injectAvailableModules } from './app-modules';
import { DashboardLayoutApi } from './dashboard-layout-api';
import type { DashboardLayoutDto } from '@fr-tech/shared/util-api-contracts/identity/types';

/** Wait after the last change before saving (a drag is one change). */
export const SAVE_DEBOUNCE_MS = 600;
const CACHE_PREFIX = 'fr-dashboard:';

/** Layouts kept for "Cofnij" (this session only). */
export const MAX_HISTORY = 30;
/** Wait before sending again after the Gateway refused with 429 (too many saves). */
export const RETRY_AFTER_LIMIT_MS = 5000;

interface Snapshot {
  desktop: readonly GridTile[];
  mobile: readonly GridTile[] | null;
}

/** Snackbar after a change (SPEC § 4.10, variant Sukces). */
export type LayoutChange =
  'pinned' | 'unpinned' | 'added' | 'moved' | 'resized';

const CHANGE_TITLES: Readonly<Record<LayoutChange, CommonKey>> = {
  pinned: 'dashboardLayout.pinned',
  unpinned: 'dashboardLayout.unpinned',
  added: 'dashboardLayout.added',
  moved: 'dashboardLayout.moved',
  resized: 'dashboardLayout.resized',
};

interface LayoutState {
  /** Saved layout, also with modules the user cannot open now (they come back on the same place). */
  desktop: readonly GridTile[];
  /** null: the phone layout is derived from the desktop one. */
  mobile: readonly GridTile[] | null;
  version: number;
  /** Whose layout this is (null: nobody loaded yet). */
  owner: string | null;
  loaded: boolean;
  /** Changed locally, not saved yet (offline or waiting for the debounce). */
  dirty: boolean;
  /** Layouts before each change of this session, the last one first to undo. */
  history: readonly Snapshot[];
}

const initialState: LayoutState = {
  desktop: [],
  mobile: null,
  version: 0,
  owner: null,
  loaded: false,
  dirty: false,
  history: [],
};

interface CachedLayout {
  desktop: readonly GridTile[];
  mobile: readonly GridTile[] | null;
  version: number;
}

function isTileArray(value: unknown): value is GridTile[] {
  return (
    Array.isArray(value) &&
    value.every(
      (tile: unknown) =>
        typeof tile === 'object' &&
        tile !== null &&
        'module' in tile &&
        typeof tile.module === 'string' &&
        'x' in tile &&
        typeof tile.x === 'number' &&
        'y' in tile &&
        typeof tile.y === 'number' &&
        'w' in tile &&
        typeof tile.w === 'number' &&
        'h' in tile &&
        typeof tile.h === 'number',
    )
  );
}

function readCache(owner: string): CachedLayout | null {
  try {
    const raw = localStorage.getItem(CACHE_PREFIX + owner);
    if (!raw) return null;
    const value: unknown = JSON.parse(raw);
    if (
      typeof value === 'object' &&
      value !== null &&
      'desktop' in value &&
      isTileArray(value.desktop) &&
      'mobile' in value &&
      (value.mobile === null || isTileArray(value.mobile)) &&
      'version' in value &&
      typeof value.version === 'number'
    ) {
      return {
        desktop: value.desktop,
        mobile: value.mobile,
        version: value.version,
      };
    }
  } catch {
    // Storage unavailable or broken: start from the server.
  }
  return null;
}

/** A speed-up only: kept with functional cookie consent (cookie banner). */
function writeCache(owner: string, layout: CachedLayout): void {
  if (!functionalStorageAllowed()) return;
  try {
    localStorage.setItem(CACHE_PREFIX + owner, JSON.stringify(layout));
  } catch {
    // Private mode, full storage: the server copy is enough.
  }
}

/** The part of a server layout the store keeps. */
function fromServer(layout: DashboardLayoutDto): CachedLayout {
  return {
    desktop: layout.desktop,
    mobile: layout.mobile,
    version: layout.version,
  };
}

/**
 * The dashboard layout of the signed-in account (docs/ARCHITECTURE.md § 4):
 * one state for the dashboard and the pins in the sidebar. Changes apply at
 * once (optimistic), are kept in localStorage (`fr-dashboard:{userId}`, also
 * offline) and saved with `PUT /Identity/Dashboard` 600 ms after the last one.
 * 409: another device saved first, its layout wins. Other failure: the last
 * saved layout comes back.
 */
export const DashboardLayoutStore = signalStore(
  { providedIn: 'root' },
  withState(initialState),
  withProps(() => {
    /** Last layout the server confirmed (restored after a failed save). */
    const saved: { value: CachedLayout | null } = { value: null };
    const timer: { value: ReturnType<typeof setTimeout> | undefined } = {
      value: undefined,
    };
    return {
      _api: inject(DashboardLayoutApi),
      _auth: inject(AuthStore),
      _snackbar: inject(SnackbarStore),
      _transloco: inject(TranslocoService),
      _available: injectAvailableModules(),
      _saved: saved,
      _timer: timer,
    };
  }),
  withComputed(({ desktop, mobile, history, _available }) => {
    const visible = (tiles: readonly GridTile[]) => {
      const keys = new Set<string>(_available().map((module) => module.key));
      return tiles.filter((tile) => keys.has(tile.module));
    };
    const mobileLayout = computed(() => mobile() ?? deriveMobile(desktop()));
    return {
      /** Tiles to draw on a computer: modules without access are hidden, not removed. */
      desktopTiles: computed(() => visible(desktop())),
      mobileTiles: computed(() => visible(mobileLayout())),
      pinnedKeys: computed(
        () => new Set<string>(desktop().map((tile) => tile.module)),
      ),
      canUndo: computed(() => history().length > 0),
    };
  }),
  withMethods((store) => {
    const owner = () => store._auth.user()?.id ?? null;
    const translate = (key: CommonKey) => store._transloco.translate(key);

    const persist = () => {
      const id = store.owner();
      if (id) {
        writeCache(id, {
          desktop: store.desktop(),
          mobile: store.mobile(),
          version: store.version(),
        });
      }
    };

    /** Takes a server layout; `clearHistory` when it replaces what the user sees (not after their own save). */
    const apply = (layout: CachedLayout, clearHistory: boolean) => {
      store._saved.value = layout;
      patchState(store, {
        desktop: layout.desktop,
        mobile: layout.mobile,
        version: layout.version,
        dirty: false,
        ...(clearHistory ? { history: [] } : {}),
      });
      persist();
    };

    const save = async (): Promise<void> => {
      if (!store.dirty() || !store.owner()) return;
      if (typeof navigator !== 'undefined' && !navigator.onLine) return; // sent on `online`
      const sent = { desktop: store.desktop(), mobile: store.mobile() };
      try {
        const result = await store._api.save(
          store.version(),
          sent.desktop,
          sent.mobile,
        );
        if (
          store.desktop() === sent.desktop &&
          store.mobile() === sent.mobile
        ) {
          apply(fromServer(result), false);
        } else {
          // Changed again while saving: keep the new tiles, take the new version.
          store._saved.value = fromServer(result);
          patchState(store, { version: result.version });
          schedule();
        }
      } catch (error) {
        if (apiErrorCode(error) === 'DASHBOARD_CONFLICT') {
          try {
            apply(fromServer(await store._api.get()), true);
          } catch {
            patchState(store, { history: [] });
            // Keep the local layout; the next change tries again.
          }
          store._snackbar.warning(
            translate('dashboardLayout.conflict'),
            translate('dashboardLayout.conflictText'),
          );
          return;
        }
        if (error instanceof HttpErrorResponse && error.status === 0) {
          return; // offline: stays dirty, sent on `online`
        }
        if (error instanceof HttpErrorResponse && error.status === 429) {
          // Too many saves from this address: stays dirty, tried again shortly, no message.
          clearTimeout(store._timer.value);
          store._timer.value = setTimeout(
            () => void save(),
            RETRY_AFTER_LIMIT_MS,
          );
          return;
        }
        const previous = store._saved.value;
        if (previous) apply(previous, true);
        else patchState(store, { history: [] });
        store._snackbar.error(
          translate('dashboardLayout.saveFailed'),
          translate('dashboardLayout.saveFailedText'),
        );
      }
    };

    function schedule(): void {
      clearTimeout(store._timer.value);
      store._timer.value = setTimeout(() => void save(), SAVE_DEBOUNCE_MS);
    }

    const change = (
      desktop: readonly GridTile[],
      mobile: readonly GridTile[] | null,
      kind: LayoutChange | null,
    ) => {
      const before: Snapshot = {
        desktop: store.desktop(),
        mobile: store.mobile(),
      };
      patchState(store, {
        desktop,
        mobile,
        dirty: true,
        history: [...store.history(), before].slice(-MAX_HISTORY),
      });
      persist();
      schedule();
      if (kind) {
        store._snackbar.success(
          translate(CHANGE_TITLES[kind]),
          translate('dashboardLayout.savedText'),
        );
      }
    };

    /** Adds a module at the first free place of both layouts. */
    const addTile = (
      key: TileModuleKey,
      w: number,
      h: number,
      kind: LayoutChange,
    ) => {
      const desktop = [
        ...store.desktop(),
        { module: key, ...findSpot(store.desktop(), w, h, DESKTOP_COLUMNS) },
      ];
      const current = store.mobile();
      const mobile = current
        ? [
            ...current,
            {
              module: key,
              ...findSpot(
                current,
                Math.min(w, MOBILE_COLUMNS),
                h,
                MOBILE_COLUMNS,
              ),
            },
          ]
        : null;
      change(desktop, mobile, kind);
    };

    /**
     * Draws the cached layout at once, then takes the server one. Again
     * after another user signs in. Never throws.
     */
    const load = async (): Promise<void> => {
      const id = owner();
      if (!id) return;
      if (store.owner() !== id) {
        const cached = readCache(id);
        patchState(store, {
          ...initialState,
          owner: id,
          ...(cached ?? {}),
          loaded: cached !== null,
        });
        store._saved.value = cached;
      }
      if (store.dirty()) {
        await save();
        return;
      }
      try {
        apply(fromServer(await store._api.get()), true);
      } catch {
        // Offline or the server failed: the cached layout stays.
      }
      patchState(store, { loaded: true });
    };

    const remove = (
      key: string,
      kind: LayoutChange | null = 'unpinned',
    ): void => {
      const mobile = store.mobile();
      change(
        store.desktop().filter((tile) => tile.module !== key),
        mobile ? mobile.filter((tile) => tile.module !== key) : null,
        kind,
      );
    };

    return {
      load,

      /** Loads once per signed-in user (the sidebar on every page). */
      ensureLoaded(): Promise<void> {
        const id = owner();
        return id && store.owner() === id && store.loaded()
          ? Promise.resolve()
          : load();
      },

      isPinned(key: string): boolean {
        return store.pinnedKeys().has(key);
      },

      /** Pin in the sidebar: 1×1 on the first free place, or remove. */
      toggle(key: TileModuleKey): void {
        if (store.pinnedKeys().has(key)) {
          remove(key);
        } else {
          addTile(key, 1, 1, 'pinned');
        }
      },

      /**
       * Adds a module from the panel: at `rect` (dropped there; tiles in the way
       * slide down) or on the first free place, 2×1 (1×1 on one column).
       * `false` when it is already pinned or the place is below row 100.
       */
      add(
        key: TileModuleKey,
        onPhone: boolean,
        rect?: GridRect,
        kind: LayoutChange | null = null,
      ): boolean {
        if (store.pinnedKeys().has(key)) return false;
        const columns = onPhone ? MOBILE_COLUMNS : DESKTOP_COLUMNS;
        const size = defaultAddSize(columns);
        const grow = (
          base: readonly GridTile[],
          cols: number,
          at?: GridRect,
        ) => {
          if (!at) {
            const w = Math.min(size.w, cols);
            return [
              ...base,
              { module: key, ...findSpot(base, w, size.h, cols) },
            ];
          }
          return place([...base, { module: key, ...at }], key, at);
        };
        const mobileBase = store.mobile() ?? deriveMobile(store.desktop());
        const desktop = grow(
          store.desktop(),
          DESKTOP_COLUMNS,
          onPhone ? undefined : rect,
        );
        const phone = grow(
          mobileBase,
          MOBILE_COLUMNS,
          onPhone ? rect : undefined,
        );
        if (!fitsRows(desktop) || !fitsRows(phone)) return false;
        // A derived phone layout stays derived unless the user changed the phone one.
        change(desktop, store.mobile() || onPhone ? phone : null, kind);
        return true;
      },

      /** Undo of the last change of this session; saved like any change. `false` with nothing to undo. */
      undo(): boolean {
        const history = store.history();
        const last = history[history.length - 1];
        if (!last) return false;
        patchState(store, {
          desktop: last.desktop,
          mobile: last.mobile,
          dirty: true,
          history: history.slice(0, -1),
        });
        persist();
        schedule();
        return true;
      },

      /** Forgets the undo steps (the grid changed shape, or the page was left). */
      clearHistory(): void {
        patchState(store, { history: [] });
      },

      remove,

      /**
       * New positions from the grid. Hidden tiles (no access now) keep their
       * places. The first change on a phone saves the phone layout explicitly.
       */
      arrange(
        tiles: readonly GridTile[],
        onPhone: boolean,
        kind: LayoutChange | null,
      ): boolean {
        if (!fitsRows(tiles)) return false;
        const changed = new Map(tiles.map((tile) => [tile.module, tile]));
        const merge = (all: readonly GridTile[]) =>
          all.map((tile) => changed.get(tile.module) ?? tile);
        if (onPhone) {
          const base = store.mobile() ?? deriveMobile(store.desktop());
          change(store.desktop(), merge(base), kind);
        } else {
          change(merge(store.desktop()), store.mobile(), kind);
        }
        return true;
      },

      /** Sends what waits (after `online`, before leaving). */
      flush(): Promise<void> {
        clearTimeout(store._timer.value);
        return save();
      },
    };
  }),
  withHooks({
    onInit(store) {
      const online = () => void store.flush();
      if (typeof window !== 'undefined') {
        window.addEventListener('online', online);
        inject(DestroyRef).onDestroy(() =>
          window.removeEventListener('online', online),
        );
      }
    },
  }),
);

export type DashboardLayoutStore = InstanceType<typeof DashboardLayoutStore>;
