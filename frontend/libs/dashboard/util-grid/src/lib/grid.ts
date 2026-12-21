/*
 * Pure functions of the dashboard grid (docs/ARCHITECTURE.md § 4, design
 * `TileGrid`, `Main`). Coordinates are 1-based: column x, row y, width w and
 * height h in cells. The backend checks the same limits (Identity `DashboardGrid`).
 */

/** A rectangle on the grid. */
export interface GridRect {
  x: number;
  y: number;
  w: number;
  h: number;
}

/** A pinned module and its place. */
export interface GridTile extends GridRect {
  module: string;
}

export const DESKTOP_COLUMNS = 4;
export const MOBILE_COLUMNS = 2;
export const MAX_TILE_HEIGHT = 3;
export const MAX_ROW = 100;
/** Below this width (px) the dashboard has 2 columns (SPEC § 5). */
export const MOBILE_BREAKPOINT = 640;

/** Size presets of the tile menu ("Rozmiar"): desktop 1×1, 2×1, 2×2, 4×1; phone 1×1, 2×1, 1×2, 2×2. */
export const DESKTOP_SIZES: readonly (readonly [number, number])[] = [
  [1, 1],
  [2, 1],
  [2, 2],
  [4, 1],
];
export const MOBILE_SIZES: readonly (readonly [number, number])[] = [
  [1, 1],
  [2, 1],
  [1, 2],
  [2, 2],
];

export function overlaps(a: GridRect, b: GridRect): boolean {
  return (
    a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h
  );
}

export function clamp(value: number, min: number, max: number): number {
  return Math.max(min, Math.min(max, value));
}

/** Passes over the tiles before giving up (the design's limit; a dashboard has at most 12 tiles). */
const MAX_PASSES = 40;

/**
 * Puts one tile at a new place or size. The moved tile wins; every tile it
 * overlaps slides down under it, and so on in cascade (design `TileGrid`,
 * `place()`, ported 1:1). Returns new objects in the original order.
 */
export function place(
  tiles: readonly GridTile[],
  module: string,
  rect: Partial<GridRect>,
): GridTile[] {
  const result = tiles.map((tile) =>
    tile.module === module ? { ...tile, ...rect } : { ...tile },
  );
  const fixed = result.find((tile) => tile.module === module);
  if (!fixed) return result;
  for (let pass = 0; pass < MAX_PASSES; pass++) {
    let moved = false;
    const order = [
      fixed,
      ...result
        .filter((tile) => tile !== fixed)
        .sort((a, b) => a.y - b.y || a.x - b.x),
    ];
    for (let i = 1; i < order.length; i++) {
      for (let j = 0; j < i; j++) {
        if (overlaps(order[i], order[j])) {
          order[i].y = order[j].y + order[j].h;
          moved = true;
        }
      }
    }
    if (!moved) break;
  }
  return result;
}

/** Row searched up to before a new tile goes to the bottom (the design's limit). */
const SEARCH_ROWS = 50;

/** First free place for a w×h tile: from the top, from the left (design `spot()`). */
export function findSpot(
  tiles: readonly GridRect[],
  w: number,
  h: number,
  columns: number,
): GridRect {
  const width = Math.min(w, columns);
  for (let y = 1; y < SEARCH_ROWS; y++) {
    for (let x = 1; x <= columns - width + 1; x++) {
      const rect = { x, y, w: width, h };
      if (!tiles.some((tile) => overlaps(tile, rect))) return rect;
    }
  }
  return { x: 1, y: SEARCH_ROWS, w: width, h };
}

/**
 * Phone layout from the desktop one (§ 2.2: `mobile: null`): tiles in reading
 * order (row, then column), at most 2 columns wide, each on the first free place.
 */
export function deriveMobile(desktop: readonly GridTile[]): GridTile[] {
  const result: GridTile[] = [];
  const ordered = [...desktop].sort((a, b) => a.y - b.y || a.x - b.x);
  for (const tile of ordered) {
    const spot = findSpot(
      result,
      Math.min(tile.w, MOBILE_COLUMNS),
      tile.h,
      MOBILE_COLUMNS,
    );
    result.push({ module: tile.module, ...spot });
  }
  return result;
}

/** Last occupied row (0 when empty). */
export function bottomRow(tiles: readonly GridRect[]): number {
  return tiles.reduce((max, tile) => Math.max(max, tile.y + tile.h - 1), 0);
}

/** Every tile ends in row {@link MAX_ROW} at the latest (the backend refuses a layout that does not). */
export function fitsRows(tiles: readonly GridRect[]): boolean {
  return tiles.every((tile) => tile.y >= 1 && tile.y + tile.h - 1 <= MAX_ROW);
}

/** Size of a tile added from the panel: 2×1 (1×1 on a single column). */
export function defaultAddSize(columns: number): { w: number; h: number } {
  return { w: Math.min(2, columns), h: 1 };
}

/**
 * The 1-based cell under a point of the board, or null outside it. `box` is the
 * board's rectangle; `rowStep` is row height plus gap.
 */
export function cellFromPoint(
  box: { left: number; top: number; width: number; height: number },
  gap: number,
  rowStep: number,
  columns: number,
  x: number,
  y: number,
): { c: number; r: number } | null {
  if (
    x < box.left ||
    x >= box.left + box.width ||
    y < box.top ||
    y >= box.top + box.height
  ) {
    return null;
  }
  const colStep = (box.width + gap) / columns;
  return {
    c: clamp(Math.floor((x - box.left) / colStep) + 1, 1, columns),
    r: clamp(Math.floor((y - box.top) / rowStep) + 1, 1, MAX_ROW),
  };
}

/** Move by one cell (tile menu "Przesuń o jedno pole"); stays inside the columns and below row 1. */
export function moveBy(
  tiles: readonly GridTile[],
  module: string,
  dx: number,
  dy: number,
  columns: number,
): GridTile[] {
  const tile = tiles.find((t) => t.module === module);
  if (!tile) return [...tiles];
  return place(tiles, module, {
    x: clamp(tile.x + dx, 1, columns - tile.w + 1),
    y: clamp(tile.y + dy, 1, MAX_ROW - tile.h + 1),
  });
}

/** New size from the tile menu; refused (unchanged) when it would leave the grid. */
export function resizeTo(
  tiles: readonly GridTile[],
  module: string,
  w: number,
  h: number,
  columns: number,
): GridTile[] {
  const tile = tiles.find((t) => t.module === module);
  if (!tile || tile.x + w - 1 > columns) return [...tiles];
  return place(tiles, module, { w, h });
}

/**
 * The desktop layout shown on a phone after the user changed the phone one:
 * kept as is, but clamped into 2 columns (a saved layout may come from an
 * older version). Used before placing.
 */
export function fitColumns(
  tiles: readonly GridTile[],
  columns: number,
): GridTile[] {
  return tiles.map((tile) => {
    const w = Math.min(tile.w, columns);
    return { ...tile, w, x: clamp(tile.x, 1, columns - w + 1) };
  });
}
