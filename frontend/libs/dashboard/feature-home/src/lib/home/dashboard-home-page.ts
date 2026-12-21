import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { AuthStore } from '@fr-tech/auth/data-access';
import {
  type AppModuleDef,
  DashboardLayoutStore,
  findAppModule,
  injectAvailableModules,
  type LayoutChange,
} from '@fr-tech/dashboard/data-access-layout';
import {
  type TileGridChange,
  TileGrid,
  type TileGridTexts,
} from '@fr-tech/dashboard/ui-tile-grid';
import {
  DESKTOP_COLUMNS,
  DESKTOP_SIZES,
  fitColumns,
  type GridTile,
  MOBILE_BREAKPOINT,
  MOBILE_COLUMNS,
  MOBILE_SIZES,
  moveBy,
  resizeTo,
} from '@fr-tech/dashboard/util-grid';
import { ModuleArt } from '@fr-tech/shared/ui';
import { injectEnterAnimation } from '@fr-tech/shared/ui/motion';
import { APP_PATHS, type TileModuleKey } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardDialogImports } from '@zard/components/dialog';

import type { HomeKey } from '../home-keys';
import {
  injectAdminTile,
  injectPhotoDropTile,
  type TileData,
  type TileTone,
} from '../tile/tile-data';
import { tileView, type TileView } from '../tile/tile-view';

/** Sizes offered by "Dodaj kafelek". */
const ADD_SIZES: readonly { w: number; h: number; label: HomeKey }[] = [
  { w: 1, h: 1, label: 'home.addDialog.sizes.1x1' },
  { w: 2, h: 1, label: 'home.addDialog.sizes.2x1' },
  { w: 2, h: 2, label: 'home.addDialog.sizes.2x2' },
];

const TONES: Readonly<Record<TileTone, string>> = {
  success: 'bg-success/15 text-success',
  warning: 'bg-warning/15 text-warning',
  muted: 'bg-muted text-muted-foreground',
};

/**
 * /app/dashboard (docs/ARCHITECTURE.md § 4): greeting, tiles of
 * pinned modules on a 4-column grid (2 on a phone), "Ułóż kafelki" with drag
 * and resize, the tile menu for keyboard users, "Dodaj kafelek", empty state.
 */
@Component({
  selector: 'app-dashboard-home',
  imports: [
    ZardSkeletonComponent,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    ZardDialogImports,
    TileGrid,
    ModuleArt,
  ],
  templateUrl: './dashboard-home-page.html',
})
export class DashboardHomePage {
  protected readonly layout = inject(DashboardLayoutStore);
  private readonly auth = inject(AuthStore);
  private readonly transloco = inject(TranslocoService);

  protected readonly available = injectAvailableModules();
  private readonly breakpoints = inject(BreakpointObserver);
  private readonly mobile = toSignal(
    this.breakpoints.observe(`(max-width: ${MOBILE_BREAKPOINT - 1}px)`),
    {
      initialValue: { matches: false, breakpoints: {} },
    },
  );
  protected readonly onPhone = computed(() => this.mobile().matches);
  private readonly touchQuery = toSignal(
    this.breakpoints.observe('(pointer: coarse)'),
    {
      initialValue: { matches: false, breakpoints: {} },
    },
  );
  protected readonly touch = computed(() => this.touchQuery().matches);

  private readonly welcomeClosed = signal(false);
  /** Hint 7: shown only right after the account is created, until closed. */
  protected readonly showWelcome = computed(
    () => this.auth.user()?.isNewAccount === true && !this.welcomeClosed(),
  );

  protected readonly securityPath = APP_PATHS.settingsSecurity;

  protected readonly editing = signal(false);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly addOpen = signal(false);
  protected readonly addKey = signal<TileModuleKey | null>(null);
  protected readonly addSize = signal(0);
  protected readonly announcement = signal('');

  protected readonly columns = computed(() =>
    this.onPhone() ? MOBILE_COLUMNS : DESKTOP_COLUMNS,
  );
  protected readonly tiles = computed(() =>
    this.onPhone()
      ? fitColumns(this.layout.mobileTiles(), MOBILE_COLUMNS)
      : this.layout.desktopTiles(),
  );
  protected readonly sizes = computed(() =>
    this.onPhone() ? MOBILE_SIZES : DESKTOP_SIZES,
  );
  protected readonly addSizes = ADD_SIZES;

  protected readonly lang = signal(this.transloco.getActiveLang());

  private readonly photoData = injectPhotoDropTile(
    computed(
      () =>
        this.layout.pinnedKeys().has('photo-drop') &&
        this.isAvailable('photo-drop'),
    ),
    this.lang,
  );
  private readonly adminData = injectAdminTile(
    computed(
      () => this.layout.pinnedKeys().has('admin') && this.isAvailable('admin'),
    ),
  );

  protected readonly texts = computed<TileGridTexts>(() => {
    // Re-read when the language changes.
    this.lang();
    const t = (key: HomeKey, params?: Record<string, string>) =>
      this.transloco.translate(key, params);
    return {
      label: t('home.gridLabel'),
      dropHere: t('home.dropHere'),
      pushDown: t('home.pushDown'),
      freeCell: t('home.freeCell'),
      resize: (tile) =>
        t('home.resize', {
          name: this.moduleName(tile.module),
          size: `${tile.w}×${tile.h}`,
        }),
    };
  });

  constructor() {
    void this.layout.ensureLoaded();
    // Header and empty state come in once the layout is known (§ 2, Motion skill).
    injectEnterAnimation(() => this.layout.loaded());
    this.transloco.langChanges$
      .pipe(takeUntilDestroyed())
      .subscribe((lang) => this.lang.set(lang));
  }

  protected module(key: string): AppModuleDef | undefined {
    return findAppModule(key);
  }

  protected data(key: string): TileData | null {
    if (key === 'photo-drop') return this.photoData();
    if (key === 'admin') return this.adminData();
    return null;
  }

  protected view(tile: GridTile): TileView {
    return tileView(tile, this.onPhone());
  }

  protected tone(tone: TileTone): string {
    return TONES[tone];
  }

  protected closeWelcome(): void {
    this.welcomeClosed.set(true);
  }

  protected toggleEditing(): void {
    this.editing.update((on) => !on);
    this.menuFor.set(null);
  }

  // ---- grid and tile menu

  protected gridChanged(change: TileGridChange): void {
    this.layout.arrange(change.tiles, this.onPhone(), change.kind);
    const tile = change.tiles.find((t) => t.module === change.module);
    if (tile) this.announce(change.kind, tile);
  }

  protected resize(tile: GridTile, w: number, h: number): void {
    const next = resizeTo(this.tiles(), tile.module, w, h, this.columns());
    this.apply(next, tile.module, 'resized');
  }

  protected move(tile: GridTile, dx: number, dy: number): void {
    const next = moveBy(this.tiles(), tile.module, dx, dy, this.columns());
    this.apply(next, tile.module, 'moved');
  }

  protected unpin(tile: GridTile): void {
    this.menuFor.set(null);
    this.layout.remove(tile.module);
    this.announce('unpinned', tile);
  }

  protected fits(tile: GridTile, w: number): boolean {
    return tile.x + w - 1 <= this.columns();
  }

  private apply(next: GridTile[], module: string, kind: LayoutChange): void {
    const tile = next.find((t) => t.module === module);
    const before = this.tiles().find((t) => t.module === module);
    if (!tile || !before) return;
    if (
      tile.x === before.x &&
      tile.y === before.y &&
      tile.w === before.w &&
      tile.h === before.h
    )
      return;
    this.layout.arrange(next, this.onPhone(), kind);
    this.announce(kind, tile);
  }

  private announce(kind: LayoutChange, tile: GridTile): void {
    const name = this.moduleName(tile.module);
    const key: HomeKey =
      kind === 'moved'
        ? 'home.live.moved'
        : kind === 'resized'
          ? 'home.live.resized'
          : kind === 'unpinned'
            ? 'home.live.unpinned'
            : 'home.live.pinned';
    this.announcement.set(
      this.transloco.translate(key, {
        name,
        x: String(tile.x),
        y: String(tile.y),
        size: `${tile.w}×${tile.h}`,
      }),
    );
  }

  private moduleName(key: string): string {
    const def = findAppModule(key);
    return def ? this.transloco.translate(def.label) : key;
  }

  private isAvailable(key: string): boolean {
    return this.available().some((m) => m.key === key);
  }

  // ---- "Dodaj kafelek"

  protected openAdd(): void {
    const first = this.available().find((m) => !this.layout.isPinned(m.key));
    this.addKey.set(first?.key ?? null);
    this.addSize.set(0);
    this.addOpen.set(true);
  }

  protected confirmAdd(): void {
    const key = this.addKey();
    const size = ADD_SIZES[this.addSize()];
    if (!key || !size) return;
    const w = Math.min(size.w, this.columns());
    this.layout.add(key, w, size.h);
    this.addOpen.set(false);
    const tile = this.layout.desktopTiles().find((t) => t.module === key);
    if (tile) this.announce('pinned', tile);
  }

  protected readonly allPinned = computed(() =>
    this.available().every((m) => this.layout.pinnedKeys().has(m.key)),
  );
}
