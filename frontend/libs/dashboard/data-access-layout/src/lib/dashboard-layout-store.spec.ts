import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import type { GridTile } from '@fr-tech/dashboard/util-grid';
import { FeatureFlags } from '@fr-tech/shared/data-access-feature-flags';
import { SnackbarStore } from '@fr-tech/shared/state';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import { DashboardLayoutApi } from './dashboard-layout-api';
import {
  DashboardLayoutStore,
  RETRY_AFTER_LIMIT_MS,
  SAVE_DEBOUNCE_MS,
} from './dashboard-layout-store';
import type { DashboardLayoutDto } from '@fr-tech/shared/util-api-contracts/identity/types';

const USER = '11111111-1111-1111-1111-111111111111';

const layout = (
  desktop: GridTile[],
  version = 1,
  mobile: GridTile[] | null = null,
): DashboardLayoutDto => ({ version, desktop, mobile, updatedAt: null });

const tile = (
  module: string,
  x: number,
  y: number,
  w = 1,
  h = 1,
): GridTile => ({
  module,
  x,
  y,
  w,
  h,
});

function setup(
  server: DashboardLayoutDto,
  options: { admin?: boolean; denied?: string[] } = {},
) {
  const api = {
    get: vi.fn(async () => server),
    save: vi.fn(
      async (
        version: number,
        desktop: readonly GridTile[],
        mobile: readonly GridTile[] | null,
      ) => layout([...desktop], version + 1, mobile ? [...mobile] : null),
    ),
  };
  const snackbar = { success: vi.fn(), warning: vi.fn(), error: vi.fn() };
  const flags = signal(true);
  TestBed.configureTestingModule({
    providers: [
      provideI18nTesting(),
      { provide: DashboardLayoutApi, useValue: api },
      { provide: SnackbarStore, useValue: snackbar },
      {
        provide: FeatureFlags,
        useValue: { enabled: () => flags },
      },
      {
        provide: AuthStore,
        useValue: {
          user: () => ({ id: USER }),
          isAdmin: () => options.admin ?? false,
          deniedModules: () => options.denied ?? [],
        },
      },
    ],
  });
  return { api, snackbar, store: TestBed.inject(DashboardLayoutStore) };
}

/** The visitor accepted functional storage in the cookie banner. */
function acceptFunctionalStorage(): void {
  localStorage.setItem(
    'cookie-consent',
    JSON.stringify({
      version: 1,
      functional: true,
      decidedAt: new Date().toISOString(),
    }),
  );
}

describe('DashboardLayoutStore', () => {
  beforeEach(() => {
    localStorage.clear();
    vi.useFakeTimers();
  });
  afterEach(() => vi.useRealTimers());

  it('loads the server layout and keeps a copy for the next start', async () => {
    acceptFunctionalStorage();
    const { store } = setup(layout([tile('photo-drop', 1, 1, 2, 2)], 3));
    await store.load();
    expect(store.desktopTiles()).toEqual([tile('photo-drop', 1, 1, 2, 2)]);
    expect(store.version()).toBe(3);
    expect(localStorage.getItem(`fr-dashboard:${USER}`)).toContain(
      'photo-drop',
    );
  });

  it('keeps no copy without functional cookie consent', async () => {
    const { store } = setup(layout([tile('photo-drop', 1, 1, 2, 2)], 3));
    await store.load();
    expect(store.desktopTiles()).toEqual([tile('photo-drop', 1, 1, 2, 2)]);
    expect(localStorage.getItem(`fr-dashboard:${USER}`)).toBeNull();
  });

  it('derives the phone layout while none is saved', async () => {
    const { store } = setup(layout([tile('photo-drop', 3, 1, 2, 1)]));
    await store.load();
    expect(store.mobileTiles()).toEqual([tile('photo-drop', 1, 1, 2, 1)]);
  });

  it('pins a module 1×1 on the first free place and saves once after the debounce', async () => {
    const { store, api, snackbar } = setup(layout([], 0));
    await store.load();
    store.toggle('photo-drop');
    expect(store.isPinned('photo-drop')).toBe(true);
    expect(store.desktopTiles()).toEqual([tile('photo-drop', 1, 1)]);
    expect(snackbar.success).toHaveBeenCalledWith(
      'Przypięto do pulpitu',
      'Układ pulpitu zapisany na Twoim koncie.',
    );
    expect(api.save).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
    expect(api.save).toHaveBeenCalledTimes(1);
    expect(store.version()).toBe(1);
  });

  it('unpins with the same toggle (sidebar and dashboard share the state)', async () => {
    const { store } = setup(layout([tile('photo-drop', 1, 1)]));
    await store.load();
    store.toggle('photo-drop');
    expect(store.isPinned('photo-drop')).toBe(false);
  });

  it('hides a module the user lost access to, but keeps its place in the layout', async () => {
    const saved = [tile('photo-drop', 1, 1), tile('admin', 2, 1)];
    const { store } = setup(layout(saved), { admin: false });
    await store.load();
    expect(store.desktopTiles().map((t) => t.module)).toEqual(['photo-drop']);
    store.arrange([tile('photo-drop', 3, 2)], false, 'moved');
    expect(store.desktop()).toEqual([
      tile('photo-drop', 3, 2),
      tile('admin', 2, 1),
    ]);
  });

  it('saves the phone layout explicitly after the first change on a phone', async () => {
    const { store, api } = setup(layout([tile('photo-drop', 1, 1)]));
    await store.load();
    store.arrange([tile('photo-drop', 2, 1)], true, 'moved');
    await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
    expect(api.save).toHaveBeenCalledWith(
      1,
      [tile('photo-drop', 1, 1)],
      [tile('photo-drop', 2, 1)],
    );
  });

  it('takes the other device layout on 409 and warns', async () => {
    const { store, api, snackbar } = setup(layout([], 1));
    await store.load();
    api.save.mockRejectedValueOnce(
      new HttpErrorResponse({
        status: 409,
        error: { code: 'DASHBOARD_CONFLICT', reason: 'x' },
      }),
    );
    api.get.mockResolvedValueOnce(layout([tile('admin', 1, 1)], 5));
    store.toggle('photo-drop');
    await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
    expect(store.version()).toBe(5);
    expect(store.desktop()).toEqual([tile('admin', 1, 1)]);
    expect(snackbar.warning).toHaveBeenCalledWith(
      'Pulpit zmienił się na innym urządzeniu',
      expect.any(String),
    );
  });

  it('restores the last saved layout when saving fails', async () => {
    const { store, api, snackbar } = setup(
      layout([tile('photo-drop', 1, 1)], 2),
    );
    await store.load();
    api.save.mockRejectedValueOnce(new HttpErrorResponse({ status: 500 }));
    store.remove('photo-drop');
    await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
    expect(store.desktop()).toEqual([tile('photo-drop', 1, 1)]);
    expect(snackbar.error).toHaveBeenCalled();
  });

  it('keeps changes made offline and sends them when the network is back', async () => {
    const { store, api } = setup(layout([], 1));
    await store.load();
    api.save.mockRejectedValueOnce(new HttpErrorResponse({ status: 0 }));
    store.add('photo-drop', false);
    await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
    expect(store.dirty()).toBe(true);
    expect(store.desktop()).toEqual([tile('photo-drop', 1, 1, 2, 1)]);
    await store.flush();
    expect(api.save).toHaveBeenCalledTimes(2);
    expect(store.dirty()).toBe(false);
  });

  it('draws the cached layout before the server answers', async () => {
    localStorage.setItem(
      `fr-dashboard:${USER}`,
      JSON.stringify({
        desktop: [tile('photo-drop', 2, 1)],
        mobile: null,
        version: 4,
      }),
    );
    const { store, api } = setup(layout([tile('photo-drop', 2, 1)], 4));
    api.get.mockImplementationOnce(() => new Promise(() => undefined));
    void store.load();
    expect(store.desktopTiles()).toEqual([tile('photo-drop', 2, 1)]);
    expect(store.loaded()).toBe(true);
  });

  describe('undo and add from the panel', () => {
    it('keeps a step for every change and undoes it through the normal save', async () => {
      const { store, api, snackbar } = setup(layout([], 1));
      await store.load();
      expect(store.canUndo()).toBe(false);
      expect(store.add('photo-drop', false)).toBe(true);
      expect(snackbar.success).not.toHaveBeenCalled();
      store.arrange([tile('photo-drop', 3, 2, 2, 1)], false, null);
      expect(store.canUndo()).toBe(true);
      expect(store.undo()).toBe(true);
      expect(store.desktop()).toEqual([tile('photo-drop', 1, 1, 2, 1)]);
      expect(store.undo()).toBe(true);
      expect(store.desktop()).toEqual([]);
      expect(store.canUndo()).toBe(false);
      expect(store.undo()).toBe(false);
      await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
      expect(api.save).toHaveBeenCalledTimes(1);
      expect(api.save.mock.calls[0][1]).toEqual([]);
    });

    it('keeps at most 30 steps', async () => {
      const { store } = setup(layout([tile('photo-drop', 1, 1)], 1));
      await store.load();
      for (let i = 0; i < 35; i++) {
        store.arrange([tile('photo-drop', 1 + (i % 2), 1)], false, null);
      }
      let steps = 0;
      while (store.undo()) steps++;
      expect(steps).toBe(30);
    });

    it('keeps the steps after its own save, drops them on a conflict, a failed save and a new load', async () => {
      const { store, api } = setup(layout([tile('photo-drop', 1, 1)], 1));
      await store.load();
      store.arrange([tile('photo-drop', 2, 1)], false, null);
      await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
      expect(store.canUndo()).toBe(true);

      api.save.mockRejectedValueOnce(
        new HttpErrorResponse({
          status: 409,
          error: { code: 'DASHBOARD_CONFLICT' },
        }),
      );
      store.arrange([tile('photo-drop', 3, 1)], false, null);
      await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
      expect(store.canUndo()).toBe(false);

      store.arrange([tile('photo-drop', 4, 1)], false, null);
      api.save.mockRejectedValueOnce(new HttpErrorResponse({ status: 500 }));
      await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
      expect(store.canUndo()).toBe(false);

      store.arrange([tile('photo-drop', 2, 1)], false, null);
      expect(store.canUndo()).toBe(true);
      await store.flush();
      await store.load();
      expect(store.canUndo()).toBe(false);
    });

    it('treats 429 like a missing network: no rollback, no message, tried again after 5 s', async () => {
      const { store, api, snackbar } = setup(
        layout([tile('photo-drop', 1, 1)], 1),
      );
      await store.load();
      api.save.mockRejectedValueOnce(new HttpErrorResponse({ status: 429 }));
      store.arrange([tile('photo-drop', 3, 1)], false, null);
      await vi.advanceTimersByTimeAsync(SAVE_DEBOUNCE_MS);
      expect(store.desktop()).toEqual([tile('photo-drop', 3, 1)]);
      expect(store.dirty()).toBe(true);
      expect(snackbar.error).not.toHaveBeenCalled();
      await vi.advanceTimersByTimeAsync(RETRY_AFTER_LIMIT_MS);
      expect(api.save).toHaveBeenCalledTimes(2);
      expect(store.dirty()).toBe(false);
    });

    it('adds at a dropped place and slides the tile in the way down', async () => {
      const { store } = setup(layout([tile('admin', 1, 1, 2, 1)], 1));
      await store.load();
      expect(store.add('photo-drop', false, { x: 1, y: 1, w: 2, h: 1 })).toBe(
        true,
      );
      expect(store.desktop()).toEqual([
        tile('admin', 1, 2, 2, 1),
        tile('photo-drop', 1, 1, 2, 1),
      ]);
      expect(store.add('photo-drop', false)).toBe(false);
    });

    it('refuses a place that would end below row 100', async () => {
      const { store } = setup(layout([], 1));
      await store.load();
      expect(store.add('photo-drop', false, { x: 1, y: 101, w: 2, h: 1 })).toBe(
        false,
      );
      expect(store.desktop()).toEqual([]);
      expect(
        store.arrange([tile('photo-drop', 1, 100, 1, 2)], false, null),
      ).toBe(false);
    });

    it('adds a 2×1 to both layouts and keeps a derived phone layout derived', async () => {
      const { store } = setup(layout([], 1));
      await store.load();
      store.add('photo-drop', false);
      expect(store.mobile()).toBeNull();
      expect(store.mobileTiles()).toEqual([tile('photo-drop', 1, 1, 2, 1)]);
    });
  });
});
