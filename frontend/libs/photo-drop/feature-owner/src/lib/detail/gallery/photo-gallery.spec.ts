import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PhotoDropApi } from '@fr-tech/photo-drop/data-access';
import type { PhotoEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import photoDropPl from '../../../i18n/pl.json';
import { galleryEvent, upload, uploadPage } from './gallery-fixtures';
import { PhotoGallery } from './photo-gallery';

describe('PhotoGallery', () => {
  const api = {
    uploads: vi.fn(),
    thumbnailUrl: vi.fn(
      (id: string, uploadId: string) => `/t/${id}/${uploadId}`,
    ),
  };

  beforeEach(() => {
    api.uploads.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideTanStackQuery(
          () =>
            new QueryClient({ defaultOptions: { queries: { retry: false } } }),
        ),
        provideI18nTesting({ photoDrop: photoDropPl }),
        { provide: PhotoDropApi, useValue: api },
      ],
    });
  });

  async function render(
    event: PhotoEventDto = galleryEvent(),
    total = 3,
    wait = true,
  ) {
    const fixture = TestBed.createComponent(PhotoGallery);
    fixture.componentRef.setInput('event', event);
    fixture.componentRef.setInput('total', total);
    if (wait) await settle(fixture);
    else fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el };
  }

  async function settle(fixture: {
    detectChanges(): void;
    whenStable(): Promise<unknown>;
  }) {
    for (let i = 0; i < 3; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
  }

  const button = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent.trim() === text,
    );

  it('shows a busy status with skeletons while the first page loads', async () => {
    api.uploads.mockReturnValue(new Promise(() => undefined));
    const { el } = await render(galleryEvent(), 3, false);
    expect(el.querySelector('[aria-busy="true"]')).not.toBeNull();
    expect(el.querySelector('[role="status"]')?.textContent).toContain(
      'Ładowanie zdjęć…',
    );
    expect(el.querySelectorAll('z-skeleton').length).toBeGreaterThan(0);
    expect(el.querySelector('img')).toBeNull();
  });

  it('shows an alert with a retry when loading fails', async () => {
    api.uploads.mockRejectedValueOnce(new Error('boom'));
    const { fixture, el } = await render();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Nie udało się załadować zdjęć',
    );
    api.uploads.mockResolvedValue(uploadPage([upload('u1', 'a.jpg')]));
    button(el, 'Spróbuj ponownie')?.click();
    await settle(fixture);
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.querySelectorAll('li img')).toHaveLength(1);
  });

  it('shows the empty state with the guest link', async () => {
    api.uploads.mockResolvedValue(uploadPage([]));
    const { el } = await render();
    expect(el.textContent).toContain('Nie ma jeszcze zdjęć');
    expect(el.querySelector('a')?.textContent.trim()).toBe('Link dla gości');
    expect(button(el, 'Siatka')).toBeDefined();
  });

  it('renders tiles as preview buttons with the file name as text only', async () => {
    api.uploads.mockResolvedValue(
      uploadPage([
        upload('u1', 'Pomost.jpg'),
        upload('u2', '<img src=x onerror=alert(1)>.jpg', { guestName: null }),
      ]),
    );
    const { el } = await render();
    const tiles = Array.from(el.querySelectorAll('li > button'));
    expect(tiles.map((t) => t.getAttribute('aria-label'))).toEqual([
      'Otwórz podgląd: Pomost.jpg',
      'Otwórz podgląd: <img src=x onerror=alert(1)>.jpg',
    ]);
    const img = tiles[0].querySelector('img');
    expect(img?.getAttribute('alt')).toBe('Pomost.jpg');
    expect(img?.getAttribute('loading')).toBe('lazy');
    expect(img?.getAttribute('src')).toBe('/t/e1/u1');
    expect(el.querySelectorAll('li img')).toHaveLength(2);
    expect(el.textContent).toContain('Kasia ·');
    expect(el.textContent).toContain('Gość ·');
    expect(el.querySelector('h2')?.textContent).toContain('Zdjęcia gości');
    expect(el.querySelector('h2')?.textContent).toContain('(3)');
  });

  it('switches between grid, list and compact grid', async () => {
    api.uploads.mockResolvedValue(uploadPage([upload('u1', 'a.jpg')]));
    const { fixture, el } = await render();
    const grid = () => el.querySelector('ul.grid');
    expect(grid()?.className).toContain('grid-cols-2');
    expect(button(el, 'Siatka')?.getAttribute('aria-pressed')).toBe('true');

    button(el, 'Gęsta siatka')?.click();
    await settle(fixture);
    expect(grid()?.className).toContain('grid-cols-3');
    expect(grid()?.className).toContain('@[880px]:grid-cols-6');

    button(el, 'Lista')?.click();
    await settle(fixture);
    expect(button(el, 'Gęsta siatka')).toBeUndefined();
    const heads = Array.from(el.querySelectorAll('th[scope="col"]')).map((h) =>
      h.textContent.trim(),
    );
    expect(heads).toEqual(['Zdjęcie', 'Dodane przez', 'Godzina']);
    expect(el.querySelector('th[scope="row"]')?.textContent.trim()).toBe(
      'a.jpg',
    );
  });

  it('pages by cursor with the button and shows the loading text', async () => {
    api.uploads
      .mockResolvedValueOnce(uploadPage([upload('u1', 'a.jpg')], 'c1'))
      .mockResolvedValueOnce(uploadPage([upload('u2', 'b.jpg')]));
    const { fixture, el } = await render();
    expect(api.uploads).toHaveBeenCalledWith('e1', null);
    expect(el.querySelectorAll('li img')).toHaveLength(1);

    button(el, 'Pokaż więcej')?.click();
    await settle(fixture);
    expect(api.uploads).toHaveBeenLastCalledWith('e1', 'c1');
    expect(el.querySelectorAll('li img')).toHaveLength(2);
    expect(button(el, 'Pokaż więcej')).toBeUndefined();
  });

  it('loads the next page by itself when the end of the list scrolls into view', async () => {
    let notify: (intersecting: boolean) => void = () => undefined;
    vi.stubGlobal(
      'IntersectionObserver',
      class {
        constructor(
          callback: (entries: { isIntersecting: boolean }[]) => void,
        ) {
          notify = (isIntersecting) => callback([{ isIntersecting }]);
        }
        observe = vi.fn();
        disconnect = vi.fn();
      },
    );
    try {
      api.uploads
        .mockResolvedValueOnce(uploadPage([upload('u1', 'a.jpg')], 'c1'))
        .mockResolvedValueOnce(uploadPage([upload('u2', 'b.jpg')]));
      const { fixture, el } = await render();
      notify(true);
      await settle(fixture);
      expect(api.uploads).toHaveBeenLastCalledWith('e1', 'c1');
      expect(el.querySelectorAll('li img')).toHaveLength(2);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('in selection mode a click on the tile selects it and does not open the preview', async () => {
    api.uploads.mockResolvedValue(
      uploadPage([upload('u1', 'Pomost.jpg'), upload('u2', 'Las.jpg')]),
    );
    const { fixture, el } = await render();
    button(el, 'Zaznacz')?.click();
    await settle(fixture);
    const tile = () =>
      el.querySelector<HTMLButtonElement>('li > button[data-photo-id="u1"]');
    tile()?.click();
    await settle(fixture);
    expect(tile()?.getAttribute('aria-pressed')).toBe('true');
    expect(el.querySelector('app-photo-viewer')).toBeNull();
    expect(el.textContent).toContain('Zaznaczone: 1');
    tile()?.click();
    await settle(fixture);
    expect(tile()?.getAttribute('aria-pressed')).toBe('false');
    expect(el.querySelector('app-photo-viewer')).toBeNull();
  });

  it('asks for no photos at all when the collection is closed', async () => {
    const { el } = await render(galleryEvent({ status: 'closed' }));
    expect(api.uploads).not.toHaveBeenCalled();
    expect(el.querySelector('img')).toBeNull();
    expect(el.textContent).toContain('Zbiórka zakończona');
    expect(
      el.querySelector('a[href^="https://drive.google.com/"]'),
    ).not.toBeNull();
  });
});
