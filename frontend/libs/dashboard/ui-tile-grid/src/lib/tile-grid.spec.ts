import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { GridTile } from '@fr-tech/dashboard/util-grid';

import { TileGrid, type TileGridChange, type TileGridTexts } from './tile-grid';

const texts: TileGridTexts = {
  label: 'Siatka kafelków',
  dropHere: 'upuść tutaj',
  pushDown: 'pozostałe zjadą w dół',
  freeCell: 'wolne pole',
  resize: (tile) => `Zmień rozmiar: ${tile.module} (teraz ${tile.w}×${tile.h})`,
};

@Component({
  imports: [TileGrid],
  template: `
    <app-tile-grid
      [tiles]="tiles()"
      [editing]="editing()"
      [texts]="texts"
      [tileTemplate]="tpl"
      (changed)="changes.push($event)"
    />
    <ng-template #tpl let-tile>
      <span class="name">{{ tile.module }}</span>
    </ng-template>
  `,
})
class Host {
  readonly tiles = signal<GridTile[]>([
    { module: 'photo-drop', x: 1, y: 1, w: 2, h: 2 },
    { module: 'admin', x: 3, y: 1, w: 1, h: 1 },
  ]);
  readonly editing = signal(false);
  readonly texts = texts;
  readonly changes: TileGridChange[] = [];
}

async function render() {
  const fixture = TestBed.createComponent(Host);
  await fixture.whenStable();
  const el: HTMLElement = fixture.nativeElement;
  const grid = el.querySelector<HTMLElement>('[role="list"]');
  if (!grid) throw new Error('no grid');
  // 4 columns of 100 px with 16 px gaps; rows 168 px.
  grid.getBoundingClientRect = () => new DOMRect(0, 0, 448, 1000);
  return { fixture, el, grid };
}

describe('TileGrid', () => {
  it('places every tile on its cells', async () => {
    const { el } = await render();
    const items = el.querySelectorAll<HTMLElement>('[role="listitem"]');
    expect(items).toHaveLength(2);
    expect(items[0].style.gridArea).toBe('1 / 1 / span 2 / span 2');
    expect(items[1].textContent).toContain('admin');
  });

  it('shows the cells, a free row and resize handles only while editing', async () => {
    const { fixture, el } = await render();
    expect(el.querySelector('button')).toBeNull();
    fixture.componentInstance.editing.set(true);
    await fixture.whenStable();
    // 2 rows of tiles + 1 free row, at least 3 rows of 4 cells.
    expect(
      el.querySelectorAll('[role="list"] > [aria-hidden="true"]').length,
    ).toBe(12);
    expect(el.textContent).toContain('wolne pole');
    const handle = el.querySelector('button');
    expect(handle?.getAttribute('aria-label')).toBe(
      'Zmień rozmiar: photo-drop (teraz 2×2)',
    );
  });

  it('resizes with the handle and pushes the tile below', async () => {
    const { fixture, el } = await render();
    fixture.componentInstance.editing.set(true);
    await fixture.whenStable();
    const handle = el.querySelectorAll('button')[1]; // admin
    handle.dispatchEvent(
      new PointerEvent('pointerdown', {
        clientX: 330,
        clientY: 10,
        bubbles: true,
      }),
    );
    document.dispatchEvent(
      new PointerEvent('pointermove', { clientX: 440, clientY: 200 }),
    );
    await fixture.whenStable();
    expect(el.textContent).toContain('2×2');
    expect(el.textContent).toContain('upuść tutaj');
    document.dispatchEvent(new PointerEvent('pointerup'));
    const change = fixture.componentInstance.changes[0];
    expect(change.kind).toBe('resized');
    expect(change.tiles.find((t) => t.module === 'admin')).toEqual({
      module: 'admin',
      x: 3,
      y: 1,
      w: 2,
      h: 2,
    });
  });

  it('does not emit when the size did not change', async () => {
    const { fixture, el } = await render();
    fixture.componentInstance.editing.set(true);
    await fixture.whenStable();
    const handle = el.querySelectorAll('button')[1];
    handle.dispatchEvent(
      new PointerEvent('pointerdown', {
        clientX: 330,
        clientY: 10,
        bubbles: true,
      }),
    );
    document.dispatchEvent(new PointerEvent('pointerup'));
    expect(fixture.componentInstance.changes).toEqual([]);
  });
});
