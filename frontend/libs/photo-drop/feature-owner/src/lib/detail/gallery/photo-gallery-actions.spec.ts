import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PhotoDropApi } from '@fr-tech/photo-drop/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import photoDropPl from '../../../i18n/pl.json';
import { galleryEvent, upload, uploadPage } from './gallery-fixtures';
import { PhotoGallery } from './photo-gallery';

describe('PhotoGallery selection and viewer', () => {
  const api = {
    uploads: vi.fn(),
    deleteUploads: vi.fn(),
    thumbnailUrl: vi.fn(
      (id: string, uploadId: string) => `/t/${id}/${uploadId}`,
    ),
    previewUrl: vi.fn((id: string, uploadId: string) => `/p/${id}/${uploadId}`),
  };
  const items = () => [
    upload('u1', 'Pomost.jpg'),
    upload('u2', 'Ognisko.jpg'),
    upload('u3', 'Film.mp4', { mimeType: 'video/mp4' }),
  ];
  const original = {
    showModal: HTMLDialogElement.prototype.showModal,
    close: HTMLDialogElement.prototype.close,
  };

  beforeEach(() => {
    // jsdom has no modal dialog: a minimal stand-in.
    HTMLDialogElement.prototype.showModal = function showModal() {
      this.setAttribute('open', '');
    };
    HTMLDialogElement.prototype.close = function close() {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    };
    api.uploads.mockReset();
    api.deleteUploads.mockReset();
    api.uploads.mockResolvedValue(uploadPage(items()));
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

  afterEach(() => {
    HTMLDialogElement.prototype.showModal = original.showModal;
    HTMLDialogElement.prototype.close = original.close;
    document.body.replaceChildren();
  });

  async function settle(fixture: {
    detectChanges(): void;
    whenStable(): Promise<unknown>;
  }) {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
  }

  async function render() {
    const fixture = TestBed.createComponent(PhotoGallery);
    fixture.componentRef.setInput('event', galleryEvent());
    fixture.componentRef.setInput('total', 3);
    document.body.appendChild(fixture.nativeElement);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    const button = (text: string) =>
      Array.from(el.querySelectorAll('button')).find(
        (b) => b.textContent.trim() === text,
      );
    const pick = (name: string) =>
      el.querySelector<HTMLInputElement>(
        `input[aria-label="Zaznacz zdjęcie: ${name}"]`,
      );
    const tile = (name: string) =>
      el.querySelector<HTMLButtonElement>(
        `button[aria-label="Otwórz podgląd: ${name}"]`,
      );
    return { fixture, el, button, pick, tile };
  }

  describe('selection', () => {
    it('shows checkboxes only in the selection mode and counts the picks', async () => {
      const { fixture, el, button, pick } = await render();
      expect(pick('Pomost.jpg')).toBeNull();

      button('Zaznacz')?.click();
      await settle(fixture);
      expect(button('Zakończ wybór')).toBeDefined();
      expect(el.textContent).toContain('Zaznaczone: 0');
      expect(button('Usuń')?.disabled).toBe(true);
      expect(el.querySelector('details summary')?.textContent).toContain(
        'Udostępnianie zdjęć',
      );
      expect(button('Udostępnij wybrane')?.disabled).toBe(true);
      expect(
        el.querySelector('a[aria-label="Otwórz folder w chmurze"]'),
      ).not.toBeNull();

      pick('Pomost.jpg')?.click();
      await settle(fixture);
      expect(el.textContent).toContain('Zaznaczone: 1');
      expect(button('Usuń')?.disabled).toBe(false);

      button('Zaznacz widoczne')?.click();
      await settle(fixture);
      expect(el.textContent).toContain('Zaznaczone: 3');

      button('Wyczyść')?.click();
      await settle(fixture);
      expect(el.textContent).toContain('Zaznaczone: 0');

      pick('Pomost.jpg')?.click();
      await settle(fixture);
      button('Zakończ wybór')?.click();
      await settle(fixture);
      expect(pick('Pomost.jpg')).toBeNull();
    });

    it('deletes everything after the confirmation and shows the result', async () => {
      api.deleteUploads.mockResolvedValue({
        deleted: ['u1', 'u2'],
        failed: [],
      });
      const { fixture, el, button, pick } = await render();
      button('Zaznacz')?.click();
      await settle(fixture);
      pick('Pomost.jpg')?.click();
      pick('Ognisko.jpg')?.click();
      await settle(fixture);
      button('Usuń')?.click();
      await settle(fixture);
      const dialog = el.querySelector('dialog');
      expect(dialog?.hasAttribute('open')).toBe(true);
      expect(dialog?.textContent).toContain('Usunąć zaznaczone zdjęcia?');
      expect(dialog?.textContent).toContain('Zaznaczone: 2');

      button('Usuń zdjęcia')?.click();
      await settle(fixture);
      expect(api.deleteUploads).toHaveBeenCalledWith('e1', ['u1', 'u2']);
      expect(el.querySelector('dialog')).toBeNull();
      expect(el.querySelector('[role="status"]')?.textContent).toContain(
        'Usunięto zdjęcia: 2.',
      );
      expect(el.textContent).toContain('Zaznaczone: 0');
    });

    it('reports a partial delete and keeps the failed photos selected', async () => {
      api.deleteUploads.mockResolvedValue({
        deleted: ['u1'],
        failed: [{ id: 'u2', code: 'storageError' }],
      });
      const { fixture, el, button, pick } = await render();
      button('Zaznacz')?.click();
      await settle(fixture);
      pick('Pomost.jpg')?.click();
      pick('Ognisko.jpg')?.click();
      await settle(fixture);
      button('Usuń')?.click();
      await settle(fixture);
      button('Usuń zdjęcia')?.click();
      await settle(fixture);

      expect(el.querySelector('[role="alert"]')?.textContent).toContain(
        'Usunięto 1 z 2.',
      );
      expect(el.textContent).toContain('Zaznaczone: 1');
      expect(pick('Ognisko.jpg')?.checked).toBe(true);
    });

    it('cancels the dialog without deleting', async () => {
      const { fixture, el, button, pick } = await render();
      button('Zaznacz')?.click();
      await settle(fixture);
      pick('Pomost.jpg')?.click();
      await settle(fixture);
      button('Usuń')?.click();
      await settle(fixture);
      button('Anuluj')?.click();
      await settle(fixture);
      expect(api.deleteUploads).not.toHaveBeenCalled();
      expect(el.querySelector('dialog')).toBeNull();
      expect(el.textContent).toContain('Zaznaczone: 1');
    });
  });

  describe('viewer', () => {
    const key = (k: string) =>
      document.dispatchEvent(new KeyboardEvent('keydown', { key: k }));
    const title = (el: HTMLElement) =>
      el.querySelector('dialog h2')?.textContent.trim();

    it('opens on the tile, moves with buttons and keys and stops at the ends', async () => {
      const { fixture, el, button, tile } = await render();
      tile('Pomost.jpg')?.click();
      await settle(fixture);
      const dialog = el.querySelector('dialog');
      expect(dialog?.hasAttribute('open')).toBe(true);
      expect(title(el)).toBe('Pomost.jpg');
      expect(dialog?.textContent).toContain('1 / 3');
      expect(
        dialog
          ?.querySelector('[aria-label="Podgląd zdjęcia"]')
          ?.getAttribute('tabindex'),
      ).toBe('0');
      expect(dialog?.querySelector('img')?.getAttribute('src')).toBe(
        '/p/e1/u1',
      );
      expect(button('Wstecz')?.disabled).toBe(true);

      button('Dalej')?.click();
      await settle(fixture);
      expect(title(el)).toBe('Ognisko.jpg');
      key('ArrowRight');
      await settle(fixture);
      expect(title(el)).toBe('Film.mp4');
      expect(button('Dalej')?.disabled).toBe(true);
      key('ArrowLeft');
      await settle(fixture);
      expect(title(el)).toBe('Ognisko.jpg');
      expect(el.querySelector('dialog [role="status"]')?.textContent).toContain(
        'Ognisko.jpg',
      );
    });

    it('zooms 100, 150 and 200 percent with disabled buttons at the limits', async () => {
      const { fixture, el, button, tile } = await render();
      tile('Pomost.jpg')?.click();
      await settle(fixture);
      const zoomIn = () =>
        el.querySelector<HTMLButtonElement>('button[aria-label="Powiększ"]');
      const zoomOut = () =>
        el.querySelector<HTMLButtonElement>('button[aria-label="Pomniejsz"]');
      expect(el.querySelector('dialog')?.textContent).toContain('100%');
      expect(zoomOut()?.disabled).toBe(true);

      zoomIn()?.click();
      await settle(fixture);
      expect(el.querySelector('dialog')?.textContent).toContain('150%');
      key('+');
      await settle(fixture);
      expect(el.querySelector('dialog')?.textContent).toContain('200%');
      expect(zoomIn()?.disabled).toBe(true);
      key('+');
      await settle(fixture);
      expect(el.querySelector('dialog')?.textContent).toContain('200%');
      key('-');
      await settle(fixture);
      expect(el.querySelector('dialog')?.textContent).toContain('150%');

      button('Dalej')?.click();
      await settle(fixture);
      expect(el.querySelector('dialog')?.textContent).toContain('100%');
    });

    it('swipes only at 100 percent', async () => {
      const { fixture, el, tile } = await render();
      tile('Pomost.jpg')?.click();
      await settle(fixture);
      const stage = el.querySelector<HTMLElement>(
        '[aria-label="Podgląd zdjęcia"]',
      );
      const touch = (type: string, x: number) => {
        const e = new MouseEvent(type, { clientX: x, clientY: 0 });
        Object.defineProperty(e, 'pointerType', { value: 'touch' });
        stage?.dispatchEvent(e);
      };
      touch('pointerdown', 200);
      touch('pointerup', 100);
      await settle(fixture);
      expect(title(el)).toBe('Ognisko.jpg');

      key('+');
      await settle(fixture);
      touch('pointerdown', 200);
      touch('pointerup', 100);
      await settle(fixture);
      expect(title(el)).toBe('Ognisko.jpg');
    });

    it('falls back to the thumbnail when the preview fails', async () => {
      const { fixture, el, tile } = await render();
      tile('Pomost.jpg')?.click();
      await settle(fixture);
      const img = el.querySelector('dialog img');
      img?.dispatchEvent(new Event('error'));
      await settle(fixture);
      expect(el.querySelector('dialog img')?.getAttribute('src')).toBe(
        '/t/e1/u1',
      );
    });

    it('shows a video as the thumbnail with a cloud link and no download', async () => {
      const { fixture, el, tile } = await render();
      tile('Film.mp4')?.click();
      await settle(fixture);
      const dialog = el.querySelector('dialog');
      expect(dialog?.querySelector('img')?.getAttribute('src')).toBe(
        '/t/e1/u3',
      );
      expect(dialog?.querySelector('video')).toBeNull();
      expect(
        dialog?.querySelector('a[href^="https://drive.google.com/"]')
          ?.textContent,
      ).toContain('Otwórz w chmurze');
      expect(dialog?.textContent).not.toContain('Pobierz');
    });

    it('returns the focus to the tile that opened it', async () => {
      const { fixture, el, button, tile } = await render();
      const opener = tile('Ognisko.jpg');
      opener?.focus();
      opener?.click();
      await settle(fixture);
      button('Dalej')?.click();
      await settle(fixture);

      button('Zamknij')?.click();
      await settle(fixture);
      expect(el.querySelector('dialog')).toBeNull();
      expect(document.activeElement).toBe(opener);
    });

    it('closes on the native close event (Esc)', async () => {
      const { fixture, el, tile } = await render();
      tile('Pomost.jpg')?.click();
      await settle(fixture);
      el.querySelector('dialog')?.dispatchEvent(new Event('close'));
      await settle(fixture);
      expect(el.querySelector('dialog')).toBeNull();
    });

    it('loads the next page on "Dalej" at the end and shows its first photo', async () => {
      api.uploads
        .mockReset()
        .mockResolvedValueOnce(uploadPage([upload('u1', 'a.jpg')], 'c1'))
        .mockResolvedValueOnce(uploadPage([upload('u2', 'b.jpg')]));
      const { fixture, el, button, tile } = await render();
      tile('a.jpg')?.click();
      await settle(fixture);
      expect(button('Dalej')?.disabled).toBe(false);
      button('Dalej')?.click();
      await settle(fixture);
      expect(api.uploads).toHaveBeenLastCalledWith('e1', 'c1');
      expect(title(el)).toBe('b.jpg');
      expect(button('Dalej')?.disabled).toBe(true);
    });
  });
});
