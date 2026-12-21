import { tileView } from './tile-view';

const tile = (w: number, h: number) => ({
  module: 'photo-drop',
  x: 1,
  y: 1,
  w,
  h,
});

describe('tileView', () => {
  it('shows only the line on a small desktop tile', () => {
    const v = tileView(tile(1, 1), false);
    expect(v).toMatchObject({
      row: false,
      showStats: false,
      showLine: true,
      showDesc: false,
      rowsMax: 0,
    });
  });

  it('shows description, stats and two rows on a large desktop tile', () => {
    const v = tileView(tile(2, 2), false);
    expect(v).toMatchObject({
      row: true,
      showStats: true,
      showLine: false,
      showDesc: true,
      rowsMax: 2,
      showOpen: true,
    });
  });

  it('shows less on a phone: a wide 2×1 tile has the line, no stats', () => {
    const v = tileView(tile(2, 1), true);
    expect(v).toMatchObject({
      row: true,
      showStats: false,
      showLine: true,
      showDesc: false,
      rowsMax: 0,
    });
  });

  it('stacks a large phone tile and keeps one row', () => {
    const v = tileView(tile(2, 2), true);
    expect(v).toMatchObject({ row: false, showStats: true, rowsMax: 1 });
  });

  it('shows a compact view in edit mode: one line, no links, no lists', () => {
    const v = tileView(tile(2, 2), false, true);
    expect(v).toMatchObject({
      edit: true,
      row: false,
      showLine: true,
      showStats: false,
      showDesc: false,
      showOpen: false,
      rowsMax: 0,
    });
    expect(tileView(tile(1, 1), true, true).edit).toBe(true);
  });
});
