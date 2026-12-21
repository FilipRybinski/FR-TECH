import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  input,
  output,
  signal,
  type TemplateRef,
  viewChild,
} from '@angular/core';
import {
  bottomRow,
  cellFromPoint,
  clamp,
  defaultAddSize,
  fitsRows,
  type GridRect,
  type GridTile,
  MAX_ROW,
  MAX_TILE_HEIGHT,
  place,
} from '@fr-tech/dashboard/util-grid';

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

/** A module dropped from the panel at `rect`. */
export interface TileGridAdd {
  module: string;
  rect: GridRect;
}

/** Which handle of a tile. */
export type HandleMode = 'move' | 'resize';

/** Texts of the grid (the parent translates them). */
export interface TileGridTexts {
  /** Accessible name of the grid. */
  label: string;
  /** Visible hint under the grid while editing. */
  hint: string;
  /** Hidden hint read with every handle ("Możesz też użyć klawiszy strzałek."). */
  keyboardHint: string;
  /** Hint in the empty grid while editing / in the view. */
  emptyEdit: string;
  emptyView: string;
  /** aria-labels of the handles of one tile ("Przeciągnij: Zbiórka zdjęć"). */
  move: (tile: GridTile) => string;
  resize: (tile: GridTile) => string;
  unpin: (tile: GridTile) => string;
  /** Short titles of the handles (tooltips). */
  moveTitle: string;
  resizeTitle: string;
  unpinTitle: string;
  /** Name of a module, for the preview and the floating label. */
  name: (module: string) => string;
}

type GestureMode = HandleMode | 'add';

interface Gesture {
  module: string;
  mode: GestureMode;
  pointer: number;
  sx: number;
  sy: number;
  started: boolean;
  /** The tile that is moved or resized; null when adding from the panel. */
  original: GridTile | null;
  target: HTMLElement;
}

/** The pointer moves this far (px) before a press becomes a drag; a shorter press is a click. */
const DRAG_THRESHOLD = 6;

const ARROWS: Readonly<Record<string, readonly [number, number]>> = {
  ArrowLeft: [-1, 0],
  ArrowRight: [1, 0],
  ArrowUp: [0, -1],
  ArrowDown: [0, 1],
};

/**
 * The dashboard grid (docs/ARCHITECTURE.md § 4, design "pulpit"): CSS grid with
 * explicit `grid-column` / `grid-row`. In edit mode every tile has three
 * 44×44 handles (move top left, unpin top right, resize bottom right) and a
 * module can be dropped from the panel. Gestures are pointer events on the
 * handles (6 px threshold, pointer capture, `pointercancel` = cancel), so a
 * touch screen needs no long press; arrows on a handle move or resize by one
 * cell (WCAG 2.5.7). The tile content is drawn by the parent.
 */
@Component({
  selector: 'app-tile-grid',
  imports: [NgTemplateOutlet],
  templateUrl: './tile-grid.html',
  host: { class: 'block' },
  styles: `
    @keyframes tile-arrive {
      from {
        transform: translateY(7px) scale(0.98);
        opacity: 0.55;
      }
      to {
        transform: none;
        opacity: 1;
      }
    }
    @media (prefers-reduced-motion: no-preference) {
      .tile-arriving {
        animation: tile-arrive 210ms cubic-bezier(0.2, 0.8, 0.2, 1) both;
      }
    }
    .grip {
      width: 13px;
      height: 17px;
      background: radial-gradient(
          circle,
          currentColor 1.25px,
          transparent 1.8px
        )
        left top / 6px 6px;
    }
    .corner {
      position: relative;
      width: 16px;
      height: 16px;
      border: solid currentColor;
      border-width: 0 2px 2px 0;
      border-radius: 0 0 3px 0;
    }
    .corner::after {
      content: '';
      position: absolute;
      right: 3px;
      bottom: 3px;
      width: 7px;
      height: 7px;
      border: solid currentColor;
      border-width: 0 2px 2px 0;
    }
    @media (forced-colors: active) {
      .handle,
      .cell,
      .ghost {
        border: 1px solid CanvasText;
      }
    }
  `,
})
export class TileGrid {
  readonly tiles = input.required<readonly GridTile[]>();
  readonly columns = input(4);
  /** Row height and gap in px: 150 / 12 (128 on a narrow page; phone 123 / 8). */
  readonly rowHeight = input(150);
  readonly gap = input(12);
  readonly editing = input(false);
  /** The module that has just been added (a short arrival animation). */
  readonly arriving = input<string | null>(null);
  /** The module whose menu is open: drawn above its neighbours. */
  readonly raised = input<string | null>(null);
  readonly texts = input.required<TileGridTexts>();
  readonly tileTemplate = input.required<TemplateRef<TileContext>>();

  readonly changed = output<TileGridChange>();
  readonly added = output<TileGridAdd>();
  readonly unpinned = output<string>();
  /** A drag ended outside the grid, with Escape or with `pointercancel`. */
  readonly cancelled = output<void>();
  /** A change would put a tile below row 100. */
  readonly noSpace = output<void>();
  /** An arrow key pressed on a handle at the edge of the grid: nothing moves. */
  readonly atEdge = output<void>();
  /** A handle was clicked without a drag: the parent opens its small menu (WCAG 2.5.7). */
  readonly handleActivated = output<{ module: string; mode: HandleMode }>();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly board = viewChild.required<ElementRef<HTMLElement>>('board');
  private readonly float = viewChild.required<ElementRef<HTMLElement>>('float');

  private gesture: Gesture | null = null;
  private cleanup: (() => void) | null = null;

  /** Where the dragged tile would land now (null: outside the grid). */
  protected readonly draft = signal<GridRect | null>(null);
  /** The tile that is being dragged (drawn faded). */
  protected readonly active = signal<string | null>(null);
  /** Name of the module on the floating label, while the pointer is outside the grid. */
  protected readonly floating = signal<string | null>(null);
  protected readonly draftName = signal('');

  protected readonly rows = computed(() => {
    const edit = this.editing();
    const minimum = edit ? (this.columns() === 2 ? 2 : 3) : 1;
    return Math.min(
      MAX_ROW,
      Math.max(minimum, bottomRow(this.tiles()) + (edit ? 1 : 0)),
    );
  });

  protected readonly cells = computed(() => {
    const result: { c: number; r: number }[] = [];
    if (!this.editing()) return result;
    for (let r = 1; r <= this.rows(); r++) {
      for (let c = 1; c <= this.columns(); c++) result.push({ c, r });
    }
    return result;
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => this.end(false));
  }

  protected area(rect: GridRect): string {
    return `${rect.y} / ${rect.x} / span ${rect.h} / span ${rect.w}`;
  }

  // ---- public

  /** Starts adding `module` from a pointer press on the panel (the parent forwards `pointerdown`). */
  startAdd(module: string, event: PointerEvent): void {
    if (!this.editing() || !event.isPrimary || event.button !== 0) return;
    this.begin(module, 'add', null, event);
  }

  /** Moves the focus to a handle (after a change made with another control). */
  focusHandle(module: string, mode: HandleMode): void {
    this.host.nativeElement
      .querySelector<HTMLElement>(
        `button[data-mode="${mode}"][data-module="${module}"]`,
      )
      ?.focus({ preventScroll: true });
  }

  /** Cancels a drag that is in progress (the parent calls it before a layout switch). */
  cancel(): boolean {
    return this.end(false);
  }

  // ---- gestures

  protected down(event: PointerEvent, tile: GridTile, mode: HandleMode): void {
    if (!this.editing() || !event.isPrimary || event.button !== 0) return;
    this.begin(tile.module, mode, tile, event);
  }

  private begin(
    module: string,
    mode: GestureMode,
    original: GridTile | null,
    event: PointerEvent,
  ): void {
    this.end(false);
    const target = event.currentTarget;
    if (!(target instanceof HTMLElement)) return;
    this.gesture = {
      module,
      mode,
      pointer: event.pointerId,
      sx: event.clientX,
      sy: event.clientY,
      started: false,
      original,
      target,
    };
    if (typeof target.setPointerCapture === 'function') {
      try {
        target.setPointerCapture(event.pointerId);
      } catch {
        // The pointer is gone already; the document listeners still end the gesture.
      }
    }
    const move = (e: PointerEvent) => this.moved(e);
    const up = (e: PointerEvent) => this.end(true, e);
    const cancel = (e: PointerEvent) => {
      if (this.gesture?.pointer === e.pointerId) this.end(false, e);
    };
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && this.gesture?.started) {
        e.preventDefault();
        e.stopPropagation();
        this.end(false);
      }
    };
    document.addEventListener('pointermove', move);
    document.addEventListener('pointerup', up);
    document.addEventListener('pointercancel', cancel);
    document.addEventListener('keydown', key, true);
    this.cleanup = () => {
      document.removeEventListener('pointermove', move);
      document.removeEventListener('pointerup', up);
      document.removeEventListener('pointercancel', cancel);
      document.removeEventListener('keydown', key, true);
      this.cleanup = null;
    };
  }

  private moved(event: PointerEvent): void {
    const gesture = this.gesture;
    if (!gesture || gesture.pointer !== event.pointerId) return;
    if (
      !gesture.started &&
      Math.hypot(event.clientX - gesture.sx, event.clientY - gesture.sy) <
        DRAG_THRESHOLD
    ) {
      return;
    }
    if (!gesture.started) {
      gesture.started = true;
      document.body.style.userSelect = 'none';
      if (gesture.original) this.active.set(gesture.module);
      this.draftName.set(this.texts().name(gesture.module));
    }
    const rect = this.draftAt(event);
    this.draft.set(rect);
    const show = rect === null && gesture.mode !== 'resize';
    this.floating.set(show ? this.draftName() : null);
    if (show) {
      const label = this.float().nativeElement;
      const x = clamp(
        event.clientX + 10,
        0,
        Math.max(0, window.innerWidth - label.offsetWidth),
      );
      const y = clamp(
        event.clientY + 12,
        0,
        Math.max(0, window.innerHeight - label.offsetHeight),
      );
      label.style.transform = `translate(${x}px, ${y}px)`;
    }
  }

  /** The rectangle the dragged module would take now, or null outside the grid. */
  private draftAt(event: PointerEvent): GridRect | null {
    const gesture = this.gesture;
    if (!gesture) return null;
    const box = this.board().nativeElement.getBoundingClientRect();
    const columns = this.columns();
    const gap = this.gap();
    const rowStep = this.rowHeight() + gap;
    const colStep = (box.width + gap) / columns;
    const original = gesture.original;
    const dx = Math.round((event.clientX - gesture.sx) / colStep);
    const dy = Math.round((event.clientY - gesture.sy) / rowStep);
    if (gesture.mode === 'resize' && original) {
      return {
        x: original.x,
        y: original.y,
        w: clamp(original.w + dx, 1, columns - original.x + 1),
        h: clamp(
          original.h + dy,
          1,
          Math.min(MAX_TILE_HEIGHT, MAX_ROW - original.y + 1),
        ),
      };
    }
    const cell = cellFromPoint(
      box,
      gap,
      rowStep,
      columns,
      event.clientX,
      event.clientY,
    );
    if (!cell) return null;
    if (gesture.mode === 'move' && original) {
      return {
        x: clamp(original.x + dx, 1, columns - original.w + 1),
        y: clamp(original.y + dy, 1, this.rows()),
        w: original.w,
        h: original.h,
      };
    }
    const { w, h } = defaultAddSize(columns);
    return {
      x: clamp(cell.c, 1, columns - w + 1),
      y: clamp(cell.r, 1, this.rows()),
      w,
      h,
    };
  }

  /** Ends the gesture; `accept` applies it at the pointer position. `true` when a drag was in progress. */
  private end(accept: boolean, event?: PointerEvent): boolean {
    const gesture = this.gesture;
    if (!gesture || (event && event.pointerId !== gesture.pointer)) {
      return false;
    }
    const rect =
      accept && gesture.started && event ? this.draftAt(event) : null;
    this.gesture = null;
    this.cleanup?.();
    this.draft.set(null);
    this.active.set(null);
    this.floating.set(null);
    document.body.style.userSelect = '';
    try {
      if (gesture.target.hasPointerCapture(gesture.pointer)) {
        gesture.target.releasePointerCapture(gesture.pointer);
      }
    } catch {
      // No pointer capture (the pointer is gone or the browser has none).
    }
    if (!gesture.started) return false;
    // The click that follows the release must not press the handle or row that was dragged.
    const swallow = (e: Event) => {
      e.stopImmediatePropagation();
      e.preventDefault();
    };
    document.addEventListener('click', swallow, true);
    setTimeout(() => document.removeEventListener('click', swallow, true), 0);
    if (!rect) {
      this.cancelled.emit();
      return true;
    }
    this.commit(
      gesture.module,
      rect,
      gesture.mode === 'resize'
        ? 'resized'
        : gesture.mode === 'move'
          ? 'moved'
          : 'added',
    );
    return true;
  }

  /** One finished change: slides the tiles in the way down, refuses rows below 100. */
  private commit(
    module: string,
    rect: GridRect,
    kind: TileGridChange['kind'] | 'added',
  ): void {
    if (kind === 'added') {
      const tiles = place([...this.tiles(), { module, ...rect }], module, rect);
      if (fitsRows(tiles)) this.added.emit({ module, rect });
      else this.noSpace.emit();
      return;
    }
    const previous = this.tiles().find((t) => t.module === module);
    if (
      !previous ||
      (previous.x === rect.x &&
        previous.y === rect.y &&
        previous.w === rect.w &&
        previous.h === rect.h)
    ) {
      return;
    }
    const tiles = place(this.tiles(), module, rect);
    if (fitsRows(tiles)) this.changed.emit({ module, kind, tiles });
    else this.noSpace.emit();
  }

  // ---- keyboard and click on a handle

  protected key(event: KeyboardEvent, tile: GridTile, mode: HandleMode): void {
    const step = ARROWS[event.key];
    if (!step || !this.editing()) return;
    event.preventDefault();
    const [dx, dy] = step;
    const columns = this.columns();
    const rect: GridRect =
      mode === 'resize'
        ? {
            x: tile.x,
            y: tile.y,
            w: clamp(tile.w + dx, 1, columns - tile.x + 1),
            h: clamp(
              tile.h + dy,
              1,
              Math.min(MAX_TILE_HEIGHT, MAX_ROW - tile.y + 1),
            ),
          }
        : {
            x: clamp(tile.x + dx, 1, columns - tile.w + 1),
            y: clamp(tile.y + dy, 1, MAX_ROW - tile.h + 1),
            w: tile.w,
            h: tile.h,
          };
    if (
      rect.x === tile.x &&
      rect.y === tile.y &&
      rect.w === tile.w &&
      rect.h === tile.h
    ) {
      this.atEdge.emit();
      return;
    }
    this.commit(tile.module, rect, mode === 'resize' ? 'resized' : 'moved');
  }

  protected activate(tile: GridTile, mode: HandleMode): void {
    this.handleActivated.emit({ module: tile.module, mode });
  }
}
