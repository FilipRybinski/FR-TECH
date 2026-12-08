import {
  CdkDrag,
  type CdkDragEnd,
  type CdkDragMove,
  type CdkDragStart,
} from '@angular/cdk/drag-drop';
import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  computed,
  DestroyRef,
  type ElementRef,
  inject,
  input,
  output,
  signal,
  type TemplateRef,
  viewChild,
} from '@angular/core';
import {
  bottomRow,
  clamp,
  type GridRect,
  type GridTile,
  MAX_ROW,
  MAX_TILE_HEIGHT,
  overlaps,
  place,
} from '@myapp/dashboard/util-grid';

/** What the parent draws inside a tile. */
export interface TileContext {
  $implicit: GridTile;
}

/** A move or a resize finished on the grid (one change, saved once). */
export interface TileGridChange {
  module: string;
  kind: 'moved' | 'resized';
  tiles: GridTile[];
}

/** Texts of the grid (the parent translates them). */
export interface TileGridTexts {
  /** Accessible name of the grid. */
  label: string;
  /** Under the preview: the place is free. */
  dropHere: string;
  /** Under the preview: other tiles will move down. */
  pushDown: string;
  /** Label of the empty cell in the first column of the last row. */
  freeCell: string;
  /** aria-label of the resize handle, for one tile ("Zmień rozmiar: … (teraz 2×2)"). */
  resize: (tile: GridTile) => string;
}

interface Gesture {
  module: string;
  mode: 'move' | 'resize';
  /** Cell of the tile that was grabbed, relative to its top-left corner. */
  dx: number;
  dy: number;
}

/** In edit mode: one empty row to drop onto, and at least 3 rows. */
const EMPTY_ROWS_IN_EDIT = 1;
const MIN_ROWS_IN_EDIT = 3;

/**
 * The dashboard grid (DASHBOARD-AND-PHOTO-DROP § 2.4, design `TileGrid`): CSS grid
 * with explicit `grid-column` / `grid-row`, drag with the Angular CDK (no
 * drop list: the pointer is mapped to a cell), a resize handle in the corner,
 * and a preview of where the tile lands. In edit mode the cells show below
 * the tiles, with one empty row at the bottom. Keyboard users use the tile
 * menu of the parent (WCAG 2.5.7); this component only draws and drags.
 */
@Component({
  selector: 'app-tile-grid',
  imports: [CdkDrag, NgTemplateOutlet],
  templateUrl: './tile-grid.html',
  host: { class: 'block' },
})
export class TileGrid {
  readonly tiles = input.required<readonly GridTile[]>();
  readonly columns = input(4);
  /** Row height and gap in px: desktop 168 / 16, phone 116 / 12. */
  readonly rowHeight = input(168);
  readonly gap = input(16);
  readonly editing = input(false);
  /** Touch layout: a tile is grabbed after holding it for 400 ms. */
  readonly touch = input(false);
  readonly texts = input.required<TileGridTexts>();
  readonly tileTemplate = input.required<TemplateRef<TileContext>>();

  readonly changed = output<TileGridChange>();

  private readonly grid = viewChild.required<ElementRef<HTMLElement>>('grid');
  private readonly gesture = signal<Gesture | null>(null);
  private readonly hover = signal<{ c: number; r: number } | null>(null);

  /** Where the tile would land now. */
  protected readonly preview = computed<GridRect | null>(() => {
    const gesture = this.gesture();
    const hover = this.hover();
    if (!gesture || !hover) return null;
    const tile = this.tiles().find((t) => t.module === gesture.module);
    if (!tile) return null;
    const cols = this.columns();
    if (gesture.mode === 'move') {
      return {
        x: clamp(hover.c - gesture.dx, 1, cols - tile.w + 1),
        y: clamp(hover.r - gesture.dy, 1, MAX_ROW),
        w: tile.w,
        h: tile.h,
      };
    }
    return {
      x: tile.x,
      y: tile.y,
      w: clamp(hover.c - tile.x + 1, 1, cols - tile.x + 1),
      h: clamp(hover.r - tile.y + 1, 1, MAX_TILE_HEIGHT),
    };
  });

  protected readonly previewCollides = computed(() => {
    const preview = this.preview();
    const module = this.gesture()?.module;
    return (
      preview !== null &&
      this.tiles().some((t) => t.module !== module && overlaps(t, preview))
    );
  });

  protected readonly rows = computed(() => {
    const preview = this.preview();
    const bottom = Math.max(
      bottomRow(this.tiles()),
      preview ? preview.y + preview.h - 1 : 0,
    );
    return this.editing()
      ? Math.max(MIN_ROWS_IN_EDIT, bottom + EMPTY_ROWS_IN_EDIT)
      : bottom;
  });

  protected readonly cells = computed(() => {
    const result: { c: number; r: number }[] = [];
    if (!this.editing()) return result;
    for (let r = 1; r <= this.rows(); r++) {
      for (let c = 1; c <= this.columns(); c++) result.push({ c, r });
    }
    return result;
  });

  protected readonly active = computed(() => this.gesture()?.module ?? null);

  private resizeCleanup: (() => void) | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.resizeCleanup?.());
  }

  protected area(rect: GridRect): string {
    return `${rect.y} / ${rect.x} / span ${rect.h} / span ${rect.w}`;
  }

  /** The cell under the pointer, inside the grid. */
  private cellAt(x: number, y: number): { c: number; r: number } {
    const box = this.grid().nativeElement.getBoundingClientRect();
    const cols = this.columns();
    const gap = this.gap();
    const colWidth = (box.width - gap * (cols - 1)) / cols;
    return {
      c: clamp(Math.floor((x - box.left) / (colWidth + gap)) + 1, 1, cols),
      r: clamp(
        Math.floor((y - box.top) / (this.rowHeight() + gap)) + 1,
        1,
        MAX_ROW,
      ),
    };
  }

  protected dragStarted(tile: GridTile, event: CdkDragStart): void {
    const start = event.event;
    const point = 'touches' in start ? start.touches[0] : start;
    const cell = point
      ? this.cellAt(point.clientX, point.clientY)
      : { c: tile.x, r: tile.y };
    this.gesture.set({
      module: tile.module,
      mode: 'move',
      dx: clamp(cell.c - tile.x, 0, tile.w - 1),
      dy: clamp(cell.r - tile.y, 0, tile.h - 1),
    });
    this.hover.set(cell);
  }

  protected dragMoved(event: CdkDragMove): void {
    this.hover.set(
      this.cellAt(event.pointerPosition.x, event.pointerPosition.y),
    );
  }

  protected dragEnded(event: CdkDragEnd): void {
    event.source.reset();
    this.finish('moved');
  }

  /** Resize handle: pointer events (the handle stops the CDK drag of the tile). */
  protected startResize(tile: GridTile, event: PointerEvent): void {
    event.preventDefault();
    event.stopPropagation();
    this.gesture.set({ module: tile.module, mode: 'resize', dx: 0, dy: 0 });
    this.hover.set({ c: tile.x + tile.w - 1, r: tile.y + tile.h - 1 });
    const move = (e: PointerEvent) =>
      this.hover.set(this.cellAt(e.clientX, e.clientY));
    const up = () => {
      this.resizeCleanup?.();
      this.finish('resized');
    };
    const cancel = () => {
      this.resizeCleanup?.();
      this.gesture.set(null);
      this.hover.set(null);
    };
    document.addEventListener('pointermove', move);
    document.addEventListener('pointerup', up);
    document.addEventListener('pointercancel', cancel);
    this.resizeCleanup = () => {
      document.removeEventListener('pointermove', move);
      document.removeEventListener('pointerup', up);
      document.removeEventListener('pointercancel', cancel);
      this.resizeCleanup = null;
    };
  }

  /** Keeps the CDK drag of the tile from starting under the handle. */
  protected stop(event: Event): void {
    event.stopPropagation();
  }

  private finish(kind: TileGridChange['kind']): void {
    const gesture = this.gesture();
    const preview = this.preview();
    this.gesture.set(null);
    this.hover.set(null);
    if (!gesture || !preview) return;
    const tile = this.tiles().find((t) => t.module === gesture.module);
    if (
      !tile ||
      (tile.x === preview.x &&
        tile.y === preview.y &&
        tile.w === preview.w &&
        tile.h === preview.h)
    ) {
      return;
    }
    this.changed.emit({
      module: gesture.module,
      kind,
      tiles: place(this.tiles(), gesture.module, preview),
    });
  }
}
