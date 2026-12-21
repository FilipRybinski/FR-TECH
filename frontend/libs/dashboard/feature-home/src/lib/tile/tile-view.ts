import type { GridTile } from '@fr-tech/dashboard/util-grid';

/** What a tile shows at its size (design `TileGrid`): phones have shorter rows, so less. */
export interface TileView {
  /** Illustration beside the text (wide) or above it. */
  row: boolean;
  /** Width (row) or height (column) of the illustration. */
  artBasis: string;
  showDesc: boolean;
  showStats: boolean;
  showLine: boolean;
  rowsMax: number;
  showOpen: boolean;
  compact: boolean;
}

export function tileView(tile: GridTile, mobile: boolean): TileView {
  const wide = tile.w >= 2;
  const tall = tile.h >= 2;
  const row = wide && !(mobile && tall);
  const rowsMax = mobile ? (wide && tall ? 1 : 0) : wide ? 2 : 1;
  return {
    row,
    artBasis: row
      ? mobile
        ? '30%'
        : '36%'
      : mobile
        ? tall
          ? '72px'
          : '36px'
        : tall
          ? '110px'
          : '58px',
    showDesc: !mobile && tall,
    showStats: wide && (!mobile || tall),
    showLine: !wide || (mobile && !tall),
    rowsMax: tall ? rowsMax : 0,
    showOpen: (!mobile && (wide || tall)) || (mobile && !wide && tall),
    compact: mobile,
  };
}
