import {
  bottomRow,
  deriveMobile,
  findSpot,
  fitColumns,
  type GridTile,
  moveBy,
  overlaps,
  place,
  resizeTo,
} from './grid';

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

/** No two tiles share a cell. */
function noOverlaps(tiles: readonly GridTile[]): boolean {
  return tiles.every((a, i) =>
    tiles.every((b, j) => i === j || !overlaps(a, b)),
  );
}

describe('overlaps', () => {
  it('detects shared cells and ignores touching edges', () => {
    expect(overlaps(tile('a', 1, 1, 2, 2), tile('b', 2, 2))).toBe(true);
    expect(overlaps(tile('a', 1, 1, 2, 1), tile('b', 3, 1))).toBe(false);
    expect(overlaps(tile('a', 1, 1, 1, 2), tile('b', 1, 3))).toBe(false);
  });
});

describe('place', () => {
  it('moves a tile to a free place without touching the others', () => {
    const tiles = [tile('a', 1, 1), tile('b', 2, 1)];
    expect(place(tiles, 'a', { x: 3, y: 2 })).toEqual([
      tile('a', 3, 2),
      tile('b', 2, 1),
    ]);
  });

  it('pushes an overlapped tile down under the moved one', () => {
    const tiles = [tile('a', 1, 1, 2, 2), tile('b', 3, 1)];
    const result = place(tiles, 'a', { x: 2 });
    expect(result[0]).toEqual(tile('a', 2, 1, 2, 2));
    expect(result[1]).toEqual(tile('b', 3, 3));
    expect(noOverlaps(result)).toBe(true);
  });

  it('cascades: a pushed tile pushes the next one', () => {
    const tiles = [
      tile('a', 1, 3, 4, 1),
      tile('b', 1, 1, 2, 2),
      tile('c', 1, 4),
    ];
    const result = place(tiles, 'a', { y: 1 });
    expect(result.find((t) => t.module === 'a')).toEqual(tile('a', 1, 1, 4, 1));
    expect(result.find((t) => t.module === 'b')?.y).toBe(2);
    expect(result.find((t) => t.module === 'c')?.y).toBe(4);
    expect(noOverlaps(result)).toBe(true);
  });

  it('grows a tile and moves what is in the way', () => {
    const tiles = [tile('a', 1, 1), tile('b', 2, 1), tile('c', 1, 2)];
    const result = place(tiles, 'a', { w: 2, h: 2 });
    expect(result[0]).toEqual(tile('a', 1, 1, 2, 2));
    expect(noOverlaps(result)).toBe(true);
    expect(result[1].y).toBeGreaterThanOrEqual(3);
  });

  it('does not change the input', () => {
    const tiles = [tile('a', 1, 1), tile('b', 1, 2)];
    place(tiles, 'a', { y: 2 });
    expect(tiles).toEqual([tile('a', 1, 1), tile('b', 1, 2)]);
  });

  it('leaves the layout as it is for an unknown module', () => {
    const tiles = [tile('a', 1, 1)];
    expect(place(tiles, 'x', { x: 3 })).toEqual(tiles);
  });
});

describe('findSpot', () => {
  it('takes the first free cell from the top, then from the left', () => {
    expect(findSpot([], 1, 1, 4)).toEqual({ x: 1, y: 1, w: 1, h: 1 });
    expect(findSpot([tile('a', 1, 1, 2, 2)], 1, 1, 4)).toEqual({
      x: 3,
      y: 1,
      w: 1,
      h: 1,
    });
  });

  it('skips places where a larger tile does not fit', () => {
    const tiles = [tile('a', 1, 1, 3, 1)];
    expect(findSpot(tiles, 2, 1, 4)).toEqual({ x: 1, y: 2, w: 2, h: 1 });
  });

  it('never makes a tile wider than the grid', () => {
    expect(findSpot([], 4, 1, 2)).toEqual({ x: 1, y: 1, w: 2, h: 1 });
  });
});

describe('deriveMobile', () => {
  it('keeps the reading order in 2 columns and narrows wide tiles', () => {
    const desktop = [
      tile('b', 3, 1, 2, 1),
      tile('a', 1, 1, 2, 2),
      tile('c', 1, 3, 4, 1),
    ];
    expect(deriveMobile(desktop)).toEqual([
      tile('a', 1, 1, 2, 2),
      tile('b', 1, 3, 2, 1),
      tile('c', 1, 4, 2, 1),
    ]);
  });

  it('packs small tiles side by side', () => {
    const result = deriveMobile([tile('a', 1, 1), tile('b', 4, 1)]);
    expect(result).toEqual([tile('a', 1, 1), tile('b', 2, 1)]);
  });
});

describe('moveBy and resizeTo', () => {
  it('moves by one cell within the columns', () => {
    const tiles = [tile('a', 4, 1)];
    expect(moveBy(tiles, 'a', 1, 0, 4)[0].x).toBe(4);
    expect(moveBy(tiles, 'a', -1, 0, 4)[0].x).toBe(3);
    expect(moveBy(tiles, 'a', 0, -1, 4)[0].y).toBe(1);
    expect(moveBy(tiles, 'a', 0, 1, 4)[0].y).toBe(2);
  });

  it('refuses a size that would leave the grid', () => {
    const tiles = [tile('a', 4, 1)];
    expect(resizeTo(tiles, 'a', 2, 1, 4)).toEqual(tiles);
    expect(resizeTo(tiles, 'a', 1, 3, 4)[0].h).toBe(3);
  });
});

describe('fitColumns and bottomRow', () => {
  it('clamps tiles into fewer columns', () => {
    expect(fitColumns([tile('a', 3, 1, 2, 1)], 2)).toEqual([
      tile('a', 1, 1, 2, 1),
    ]);
  });

  it('finds the last occupied row', () => {
    expect(bottomRow([])).toBe(0);
    expect(bottomRow([tile('a', 1, 2, 1, 3)])).toBe(4);
  });
});
