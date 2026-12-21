import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { BreakpointObserver } from '@angular/cdk/layout';
import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { AuthStore } from '@fr-tech/auth/data-access';
import {
  type AppModuleDef,
  DashboardLayoutStore,
  findAppModule,
  injectAvailableModules,
} from '@fr-tech/dashboard/data-access-layout';
import {
  type HandleMode,
  TileGrid,
  type TileGridAdd,
  type TileGridChange,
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
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import type { HomeKey } from '../home-keys';
import {
  injectAdminTile,
  injectPhotoDropTile,
  type TileData,
  type TileTone,
} from '../tile/tile-data';
import { tileView, type TileView } from '../tile/tile-view';
import { TilePanel, type PanelPress } from '../tile-panel/tile-panel';

const TONES: Readonly<Record<TileTone, string>> = {
  success: 'bg-success/15 text-success',
  warning: 'bg-warning/15 text-warning',
  muted: 'bg-muted text-muted-foreground',
};

/** The panel stands beside the grid when the page is at least this wide (px). */
const PANEL_BESIDE_MIN = 800;
/** How long a new tile plays its arrival animation (ms). */
const ARRIVING_MS = 210;

interface SkeletonBlock {
  col: number;
  row: number;
  w: number;
  h: number;
}
const SKELETON_DESKTOP: readonly SkeletonBlock[] = [
  { col: 1, row: 1, w: 2, h: 2 },
  { col: 3, row: 1, w: 2, h: 1 },
  { col: 3, row: 2, w: 2, h: 1 },
  { col: 1, row: 3, w: 4, h: 1 },
];
const SKELETON_PHONE: readonly SkeletonBlock[] = [
  { col: 1, row: 1, w: 2, h: 1 },
  { col: 1, row: 2, w: 2, h: 1 },
];

type Announce =
  | 'added'
  | 'moved'
  | 'resized'
  | 'unpinned'
  | 'undone'
  | 'cancelled'
  | 'noSpace'
  | 'atEdge'
  | 'panelClosed'
  | 'done';

const LIVE: Readonly<Record<Announce, HomeKey>> = {
  added: 'home.live.added',
  moved: 'home.live.moved',
  resized: 'home.live.resized',
  unpinned: 'home.live.unpinned',
  undone: 'home.live.undone',
  cancelled: 'home.live.cancelled',
  noSpace: 'home.live.noSpace',
  atEdge: 'home.live.atEdge',
  panelClosed: 'home.live.panelClosed',
  done: 'home.live.done',
};

/**
 * /app/dashboard (docs/ARCHITECTURE.md § 4, design "pulpit"): title, tiles of
 * pinned modules on a 4-column grid (2 on a phone) and the edit mode: panel
 * "Kafelki" beside or below the grid, handles on every tile, undo, "Gotowe".
 */
@Component({
  selector: 'app-dashboard-home',
  imports: [
    ZardSkeletonComponent,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    TileGrid,
    TilePanel,
    ModuleArt,
  ],
  templateUrl: './dashboard-home-page.html',
  host: {
    '(keydown.escape)': 'escape($event)',
    '(document:pointerdown)': 'outsideMenu($event)',
  },
})
export class DashboardHomePage {
  protected readonly layout = inject(DashboardLayoutStore);
  private readonly auth = inject(AuthStore);
  private readonly transloco = inject(TranslocoService);
  private readonly injector = inject(Injector);

  protected readonly available = injectAvailableModules();
  private readonly breakpoints = inject(BreakpointObserver);
  private readonly mobile = toSignal(
    this.breakpoints.observe(`(max-width: ${MOBILE_BREAKPOINT - 1}px)`),
    {
      initialValue: { matches: false, breakpoints: {} },
    },
  );
  protected readonly onPhone = computed(() => this.mobile().matches);

  private readonly welcomeClosed = signal(false);
  /** Hint 7: shown only right after the account is created, until closed. */
  protected readonly showWelcome = computed(
    () => this.auth.user()?.isNewAccount === true && !this.welcomeClosed(),
  );

  protected readonly securityPath = APP_PATHS.settingsSecurity;

  protected readonly editing = signal(false);
  protected readonly panelOpen = signal(false);
  protected readonly arriving = signal<string | null>(null);
  protected readonly announcement = signal('');
  /** The handle menu that is open ("Rozmiar" or "Przesuń"). */
  protected readonly menuFor = signal<{
    module: string;
    mode: HandleMode;
  } | null>(null);
  protected readonly menuModule = computed(
    () => this.menuFor()?.module ?? null,
  );
  private readonly pageWidth = signal(
    typeof window === 'undefined' ? 1280 : window.innerWidth,
  );
  protected readonly panelBeside = computed(
    () => this.panelOpen() && this.pageWidth() >= PANEL_BESIDE_MIN,
  );

  protected readonly columns = computed(() =>
    this.onPhone() ? MOBILE_COLUMNS : DESKTOP_COLUMNS,
  );
  protected readonly rowHeight = computed(() =>
    this.onPhone() ? 123 : this.pageWidth() < PANEL_BESIDE_MIN ? 128 : 150,
  );
  protected readonly gap = computed(() => (this.onPhone() ? 8 : 12));
  protected readonly tiles = computed(() =>
    this.onPhone()
      ? fitColumns(this.layout.mobileTiles(), MOBILE_COLUMNS)
      : this.layout.desktopTiles(),
  );
  protected readonly sizes = computed(() =>
    this.onPhone() ? MOBILE_SIZES : DESKTOP_SIZES,
  );
  /** Placeholders of the loading state: the grid of an empty edit view (3 rows, a phone 2), so the page does not jump. */
  protected readonly skeleton = computed(() =>
    this.onPhone() ? SKELETON_PHONE : SKELETON_DESKTOP,
  );
  protected readonly panelColumns = computed(() =>
    this.panelBeside() ? 'minmax(0, 1fr) clamp(282px, 32cqi, 356px)' : null,
  );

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
      hint: t('home.hint.edit'),
      keyboardHint: t('home.hint.keyboard'),
      emptyEdit: t('home.empty.edit'),
      emptyView: t('home.empty.view'),
      move: (tile) =>
        t('home.handle.move', { name: this.moduleName(tile.module) }),
      resize: (tile) =>
        t('home.handle.resize', { name: this.moduleName(tile.module) }),
      unpin: (tile) =>
        t('home.handle.unpin', { name: this.moduleName(tile.module) }),
      moveTitle: t('home.handle.moveTitle'),
      resizeTitle: t('home.handle.resizeTitle'),
      unpinTitle: t('home.handle.unpinTitle'),
      name: (module) => this.moduleName(module),
    };
  });

  private readonly grid = viewChild(TileGrid);
  private readonly panel = viewChild(TilePanel);
  private readonly page = viewChild<ElementRef<HTMLElement>>('page');
  private readonly addButton = viewChild('addBtn', { read: ElementRef });
  private readonly undoButton = viewChild('undoBtn', { read: ElementRef });
  private readonly doneButton = viewChild('doneBtn', { read: ElementRef });
  private readonly editButton = viewChild('editBtn', { read: ElementRef });

  constructor() {
    void this.layout.ensureLoaded();
    // Header and empty state come in once the layout is known (§ 2, Motion skill).
    injectEnterAnimation(() => this.layout.loaded());
    this.transloco.langChanges$
      .pipe(takeUntilDestroyed())
      .subscribe((lang) => this.lang.set(lang));

    // The width of the page decides where the panel stands (not the window).
    afterNextRender(() => {
      const element = this.page()?.nativeElement;
      if (!element || typeof ResizeObserver === 'undefined') return;
      const observer = new ResizeObserver((entries) => {
        const width = entries[0]?.contentRect.width;
        if (width) this.pageWidth.set(width);
      });
      observer.observe(element);
      inject(DestroyRef).onDestroy(() => observer.disconnect());
    });

    // The grid changes shape at 640 px: a drag in progress and the undo steps do not fit any more.
    let wasPhone = this.onPhone();
    effect(() => {
      const phone = this.onPhone();
      if (phone === wasPhone) return;
      wasPhone = phone;
      this.grid()?.cancel();
      this.menuFor.set(null);
      this.layout.clearHistory();
    });

    inject(DestroyRef).onDestroy(() => {
      if (this.editing()) void this.layout.flush();
    });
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
    return tileView(tile, this.onPhone(), this.editing());
  }

  protected tone(tone: TileTone): string {
    return TONES[tone];
  }

  protected closeWelcome(): void {
    this.welcomeClosed.set(true);
  }

  // ---- edit mode

  protected startEditing(): void {
    this.editing.set(true);
    this.panelOpen.set(true);
    this.after(() => {
      this.panel()?.focusClose();
      // Below the grid (a narrow page) the panel is out of sight: bring it in.
      if (!this.panelBeside()) this.panel()?.scrollIntoView();
    });
  }

  protected done(): void {
    this.grid()?.cancel();
    this.editing.set(false);
    this.panelOpen.set(false);
    this.menuFor.set(null);
    this.layout.clearHistory();
    void this.layout.flush();
    this.announce('done');
    this.after(() => this.editButton()?.nativeElement.focus());
  }

  protected openPanel(): void {
    this.panelOpen.set(true);
    this.after(() => this.panel()?.focusClose());
  }

  protected closePanel(): void {
    this.panelOpen.set(false);
    this.announce('panelClosed');
    this.after(() => this.addButton()?.nativeElement.focus());
  }

  /** Escape: closes the handle menu, else the panel. A drag is cancelled by the grid first. */
  protected escape(event: Event): void {
    if (this.menuFor()) {
      event.stopPropagation();
      this.closeMenu();
    } else if (this.editing() && this.panelOpen()) {
      this.closePanel();
    }
  }

  protected undo(): void {
    if (!this.layout.undo()) return;
    this.menuFor.set(null);
    this.announce('undone');
    this.after(() =>
      (this.layout.canUndo()
        ? this.undoButton()
        : this.doneButton()
      )?.nativeElement.focus(),
    );
  }

  // ---- grid, panel and handle menu

  protected gridChanged(change: TileGridChange): void {
    if (!this.layout.arrange(change.tiles, this.onPhone(), null)) {
      this.announce('noSpace');
      return;
    }
    this.announce(change.kind, change.module);
  }

  protected gridAdded(added: TileGridAdd): void {
    this.addModule(added.module, added.rect);
  }

  protected panelAdd(module: string): void {
    this.addModule(module);
  }

  protected panelPressed(press: PanelPress): void {
    this.grid()?.startAdd(press.module, press.event);
  }

  protected unpin(module: string): void {
    this.menuFor.set(null);
    this.layout.remove(module, null);
    this.announce('unpinned', module);
    this.after(() => {
      if (!(this.panelOpen() && this.panel()?.focusAdd(module))) {
        (this.addButton() ?? this.doneButton())?.nativeElement.focus();
      }
    });
  }

  private addModule(
    module: string,
    rect?: Parameters<DashboardLayoutStore['add']>[2],
  ): void {
    const key = this.available().find((m) => m.key === module)?.key;
    if (!key) return;
    if (!this.layout.add(key, this.onPhone(), rect, null)) {
      this.announce('noSpace');
      return;
    }
    this.announce('added', module);
    this.arriving.set(module);
    setTimeout(() => {
      if (this.arriving() === module) this.arriving.set(null);
    }, ARRIVING_MS);
    this.after(() => this.grid()?.focusHandle(module, 'move'));
  }

  protected openMenu(event: { module: string; mode: HandleMode }): void {
    const open = this.menuFor();
    if (open?.module === event.module && open.mode === event.mode) {
      this.closeMenu();
      return;
    }
    this.menuFor.set(event);
    this.after(() =>
      this.page()
        ?.nativeElement.querySelector<HTMLElement>(
          '[data-testid="handle-menu"] button:not(:disabled)',
        )
        ?.focus(),
    );
  }

  protected closeMenu(): void {
    const open = this.menuFor();
    if (!open) return;
    this.menuFor.set(null);
    this.after(() => this.grid()?.focusHandle(open.module, open.mode));
  }

  protected outsideMenu(event: Event): void {
    if (!this.menuFor()) return;
    const target = event.target;
    if (
      target instanceof Element &&
      target.closest('[data-testid="handle-menu"], .handle')
    ) {
      return;
    }
    this.menuFor.set(null);
  }

  protected fits(tile: GridTile, w: number): boolean {
    return tile.x + w - 1 <= this.columns();
  }

  protected resize(tile: GridTile, w: number, h: number): void {
    this.applyMenu(
      resizeTo(this.tiles(), tile.module, w, h, this.columns()),
      tile.module,
      'resized',
    );
  }

  protected move(tile: GridTile, dx: number, dy: number): void {
    this.applyMenu(
      moveBy(this.tiles(), tile.module, dx, dy, this.columns()),
      tile.module,
      'moved',
    );
  }

  private applyMenu(
    next: GridTile[],
    module: string,
    kind: 'moved' | 'resized',
  ): void {
    const tile = next.find((t) => t.module === module);
    const before = this.tiles().find((t) => t.module === module);
    if (!tile || !before) return;
    if (
      tile.x === before.x &&
      tile.y === before.y &&
      tile.w === before.w &&
      tile.h === before.h
    ) {
      return;
    }
    this.gridChanged({ module, kind, tiles: next });
  }

  protected gridCancelled(): void {
    this.announce('cancelled');
  }

  protected gridNoSpace(): void {
    this.announce('noSpace');
  }

  protected gridAtEdge(): void {
    this.announce('atEdge');
  }

  // ---- helpers

  private announce(kind: Announce, module?: string): void {
    const text = this.transloco.translate(LIVE[kind]);
    this.announcement.set(
      module ? `${text}: ${this.moduleName(module)}.` : text,
    );
  }

  private moduleName(key: string): string {
    const def = findAppModule(key);
    return def ? this.transloco.translate(def.label) : key;
  }

  private isAvailable(key: string): boolean {
    return this.available().some((m) => m.key === key);
  }

  /** Runs after the next render (the control to focus may not exist yet). */
  private after(callback: () => void): void {
    afterNextRender(callback, { injector: this.injector });
  }
}
