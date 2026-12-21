import { Component, signal, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { GridTile } from '@fr-tech/dashboard/util-grid';

import {
  type HandleMode,
  TileGrid,
  type TileGridAdd,
  type TileGridChange,
  type TileGridTexts,
} from './tile-grid';

const texts: TileGridTexts = {
  label: 'Siatka pulpitu',
  hint: 'Przenieś kafelek górnym uchwytem.',
  keyboardHint: 'Możesz też użyć klawiszy strzałek.',
  emptyEdit: 'Przeciągnij kafelek tutaj',
  emptyView: 'Pulpit jest pusty',
  move: (tile) => `Przeciągnij: ${tile.module}`,
  resize: (tile) => `Rozciągnij: ${tile.module}`,
  unpin: (tile) => `Odepnij: ${tile.module}`,
  moveTitle: 'Przeciągnij',
  resizeTitle: 'Rozciągnij',
  unpinTitle: 'Odepnij',
  name: (module) => module,
};

@Component({
  imports: [TileGrid],
  template: `
    <button
      type="button"
      id="source"
      (pointerdown)="grid()?.startAdd('calendar', $event)"
    >
      source
    </button>
    <app-tile-grid
      [tiles]="tiles()"
      [editing]="editing()"
      [texts]="texts"
      [tileTemplate]="tpl"
      (changed)="changes.push($event)"
      (added)="adds.push($event)"
      (unpinned)="unpins.push($event)"
      (cancelled)="cancels = cancels + 1"
      (noSpace)="noSpace = noSpace + 1"
      (atEdge)="edges = edges + 1"
      (handleActivated)="activations.push($event)"
    />
    <ng-template #tpl let-tile>
      <span class="name">{{ tile.module }}</span>
    </ng-template>
  `,
})
class Host {
  readonly grid = viewChild(TileGrid);
  readonly tiles = signal<GridTile[]>([
    { module: 'photo-drop', x: 1, y: 1, w: 2, h: 2 },
    { module: 'admin', x: 3, y: 1, w: 1, h: 1 },
  ]);
  readonly editing = signal(true);
  readonly texts = texts;
  readonly changes: TileGridChange[] = [];
  readonly adds: TileGridAdd[] = [];
  readonly unpins: string[] = [];
  readonly activations: { module: string; mode: HandleMode }[] = [];
  cancels = 0;
  noSpace = 0;
  edges = 0;
}

async function render(editing = true) {
  const fixture = TestBed.createComponent(Host);
  fixture.componentInstance.editing.set(editing);
  await fixture.whenStable();
  const el: HTMLElement = fixture.nativeElement;
  const board = el.querySelector<HTMLElement>('[role="list"]');
  if (!board) throw new Error('no grid');
  // 4 columns of 103 px with 12 px gaps (column step 115); rows 150 px (step 162).
  board.getBoundingClientRect = () => ({
    x: 0,
    y: 0,
    left: 0,
    top: 0,
    right: 448,
    bottom: 1000,
    width: 448,
    height: 1000,
    toJSON: () => ({}),
  });
  const handle = (module: string, mode: string) => {
    const found = el.querySelector<HTMLElement>(
      `button[data-mode="${mode}"][data-module="${module}"]`,
    );
    if (!found) throw new Error(`no ${mode} handle of ${module}`);
    return found;
  };
  return { fixture, el, board, handle, host: fixture.componentInstance };
}

const down = (target: Element, x: number, y: number) =>
  target.dispatchEvent(
    new PointerEvent('pointerdown', {
      clientX: x,
      clientY: y,
      pointerId: 1,
      isPrimary: true,
      button: 0,
      bubbles: true,
    }),
  );
const moveTo = (x: number, y: number) =>
  document.dispatchEvent(
    new PointerEvent('pointermove', { clientX: x, clientY: y, pointerId: 1 }),
  );
const up = (x: number, y: number) =>
  document.dispatchEvent(
    new PointerEvent('pointerup', { clientX: x, clientY: y, pointerId: 1 }),
  );
const arrow = (target: Element, key: string) =>
  target.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true }));

describe('TileGrid', () => {
  it('places every tile on its cells', async () => {
    const { el } = await render(false);
    const items = el.querySelectorAll<HTMLElement>('[role="listitem"]');
    expect(items).toHaveLength(2);
    expect(items[0].style.gridArea).toContain('span 2');
    expect(items[1].textContent).toContain('admin');
  });

  it('shows cells, handles and the hint only while editing', async () => {
    const { fixture, el, handle } = await render(false);
    expect(el.querySelector('.handle')).toBeNull();
    expect(el.querySelectorAll('.cell')).toHaveLength(0);
    fixture.componentInstance.editing.set(true);
    await fixture.whenStable();
    // 2 rows of tiles + 1 free row, 4 columns.
    expect(el.querySelectorAll('.cell')).toHaveLength(12);
    expect(handle('photo-drop', 'move').getAttribute('aria-label')).toBe(
      'Przeciągnij: photo-drop',
    );
    expect(handle('admin', 'resize').getAttribute('aria-label')).toBe(
      'Rozciągnij: admin',
    );
    expect(handle('photo-drop', 'unpin').getAttribute('aria-label')).toBe(
      'Odepnij: photo-drop',
    );
    expect(el.textContent).toContain('Przenieś kafelek górnym uchwytem.');
    expect(el.querySelector('#tile-grid-keyboard-hint')?.textContent).toContain(
      'strzałek',
    );
  });

  it('keeps 3 rows in an empty edit grid and shows the hint of each mode', async () => {
    const { fixture, el, host } = await render(true);
    host.tiles.set([]);
    await fixture.whenStable();
    expect(el.querySelectorAll('.cell')).toHaveLength(12);
    expect(
      el.querySelector('[data-testid="grid-empty"]')?.textContent,
    ).toContain('Przeciągnij kafelek tutaj');
    host.editing.set(false);
    await fixture.whenStable();
    expect(
      el.querySelector('[data-testid="grid-empty"]')?.textContent,
    ).toContain('Pulpit jest pusty');
  });

  it('a press shorter than 6 px is a click: it asks for the handle menu and moves nothing', async () => {
    const { handle, host } = await render();
    const move = handle('admin', 'move');
    down(move, 350, 20);
    moveTo(353, 22);
    up(353, 22);
    move.click();
    expect(host.changes).toEqual([]);
    expect(host.activations).toEqual([{ module: 'admin', mode: 'move' }]);
  });

  it('moves with the top handle and slides the tile in the way down', async () => {
    const { handle, host } = await render();
    down(handle('admin', 'move'), 350, 20);
    moveTo(120, 20);
    up(120, 20);
    expect(host.changes).toHaveLength(1);
    expect(host.changes[0].kind).toBe('moved');
    expect(host.changes[0].tiles).toEqual([
      { module: 'photo-drop', x: 1, y: 2, w: 2, h: 2 },
      { module: 'admin', x: 1, y: 1, w: 1, h: 1 },
    ]);
  });

  it('a drop outside the grid cancels the move', async () => {
    const { handle, host } = await render();
    down(handle('admin', 'move'), 350, 20);
    moveTo(350, -80);
    up(350, -80);
    expect(host.changes).toEqual([]);
    expect(host.cancels).toBe(1);
  });

  it('resizes with the corner handle inside the columns', async () => {
    const { handle, host } = await render();
    down(handle('admin', 'resize'), 440, 140);
    moveTo(560, 310);
    up(560, 310);
    expect(host.changes[0].kind).toBe('resized');
    expect(host.changes[0].tiles.find((t) => t.module === 'admin')).toEqual({
      module: 'admin',
      x: 3,
      y: 1,
      w: 2,
      h: 2,
    });
  });

  it('Escape and pointercancel end the drag without a change', async () => {
    const { handle, host } = await render();
    down(handle('admin', 'move'), 350, 20);
    moveTo(120, 20);
    document.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }),
    );
    up(120, 20);
    expect(host.changes).toEqual([]);
    expect(host.cancels).toBe(1);

    down(handle('admin', 'move'), 350, 20);
    moveTo(120, 20);
    document.dispatchEvent(new PointerEvent('pointercancel', { pointerId: 1 }));
    expect(host.changes).toEqual([]);
    expect(host.cancels).toBe(2);
  });

  it('shows the preview frame while dragging and the floating label outside the grid', async () => {
    const { fixture, el, handle } = await render();
    down(handle('admin', 'move'), 350, 20);
    moveTo(120, 20);
    await fixture.whenStable();
    expect(el.querySelector('.ghost')?.textContent).toContain('admin');
    expect(
      el.querySelector('[data-testid="board-wrap"]')?.getAttribute('data-drop'),
    ).toBe('true');
    moveTo(350, -80);
    await fixture.whenStable();
    expect(el.querySelector('.ghost')).toBeNull();
    expect(el.querySelector<HTMLElement>('.fixed')?.hidden).toBe(false);
    up(350, -80);
  });

  it('arrows on the handles move and resize by one cell', async () => {
    const { handle, host } = await render();
    arrow(handle('admin', 'move'), 'ArrowDown');
    expect(host.changes[0].tiles.find((t) => t.module === 'admin')).toEqual({
      module: 'admin',
      x: 3,
      y: 2,
      w: 1,
      h: 1,
    });
    arrow(handle('admin', 'resize'), 'ArrowRight');
    expect(host.changes[1].kind).toBe('resized');
    expect(host.changes[1].tiles.find((t) => t.module === 'admin')?.w).toBe(2);
  });

  it('unpins with the cross', async () => {
    const { handle, host } = await render();
    handle('photo-drop', 'unpin').click();
    expect(host.unpins).toEqual(['photo-drop']);
  });

  it('adds a module dragged from the panel onto the grid', async () => {
    const { el, host } = await render();
    const source = el.querySelector('#source');
    if (!source) throw new Error('no source');
    down(source, 700, 20);
    moveTo(130, 330);
    up(130, 330);
    expect(host.adds).toEqual([
      { module: 'calendar', rect: { x: 2, y: 3, w: 2, h: 1 } },
    ]);
  });

  it('adds nothing when the module is dropped outside the grid', async () => {
    const { el, host } = await render();
    const source = el.querySelector('#source');
    if (!source) throw new Error('no source');
    down(source, 700, 20);
    moveTo(900, 20);
    up(900, 20);
    expect(host.adds).toEqual([]);
    expect(host.cancels).toBe(1);
  });

  it('refuses a change that would push a tile below row 100', async () => {
    const { fixture, handle, host } = await render();
    host.tiles.set([
      { module: 'photo-drop', x: 1, y: 97, w: 1, h: 3 },
      { module: 'admin', x: 1, y: 100, w: 1, h: 1 },
    ]);
    await fixture.whenStable();
    arrow(handle('photo-drop', 'move'), 'ArrowDown');
    expect(host.changes).toEqual([]);
    expect(host.noSpace).toBe(1);
  });

  it('says so when an arrow key would push a tile past the edge', async () => {
    const { handle, host } = await render();
    // photo-drop stands at x 1, y 1: left and up change nothing.
    arrow(handle('photo-drop', 'move'), 'ArrowLeft');
    arrow(handle('photo-drop', 'move'), 'ArrowUp');
    expect(host.changes).toEqual([]);
    expect(host.edges).toBe(2);
    expect(host.noSpace).toBe(0);
  });
});
