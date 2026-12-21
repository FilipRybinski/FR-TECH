import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PhotoDropApi } from '@fr-tech/photo-drop/data-access';
import { SnackbarStore } from '@fr-tech/shared/state';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import photoDropPl from '../../i18n/pl.json';
import { galleryEvent } from '../detail/gallery/gallery-fixtures';
import { SharePage } from './share-page';

describe('SharePage', () => {
  const api = { event: vi.fn(), rotateCode: vi.fn() };
  const snackbar = { success: vi.fn(), error: vi.fn() };

  beforeEach(() => {
    api.event.mockReset();
    api.rotateCode.mockReset();
    snackbar.success.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideTanStackQuery(
          () =>
            new QueryClient({ defaultOptions: { queries: { retry: false } } }),
        ),
        provideI18nTesting({ photoDrop: photoDropPl }),
        { provide: PhotoDropApi, useValue: api },
        { provide: SnackbarStore, useValue: snackbar },
      ],
    });
  });

  async function render() {
    const fixture = TestBed.createComponent(SharePage);
    fixture.componentRef.setInput('eventId', 'e1');
    for (let i = 0; i < 3; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el };
  }

  const settle = async (fixture: {
    detectChanges(): void;
    whenStable(): Promise<unknown>;
  }) => {
    for (let i = 0; i < 3; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
  };

  const button = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent.trim() === text,
    );

  it('shows the link, the PIN note and who can see what', async () => {
    api.event.mockResolvedValue(
      galleryEvent({
        closesAt: '2026-10-13T19:00:00Z',
        rules: { ...galleryEvent().rules, requiresPin: true },
      }),
    );
    const { el } = await render();
    expect(el.querySelector('h1')?.textContent.trim()).toBe('Link dla gości');
    expect(el.textContent).toContain('Tylko dodawanie');
    expect(el.textContent).toContain('Zaproś do dodawania zdjęć');
    expect(el.textContent).toContain('PIN włączony · termin');
    expect(el.textContent).toContain('Przekaż PIN osobno.');
    expect(el.textContent).toContain('Dostęp do zbiórki');
    expect(el.querySelector('input')?.value).toBe(
      'https://example.test/e/ABC123',
    );
    expect(button(el, 'Kopiuj link')).toBeDefined();
    expect(el.querySelector('a')?.textContent.trim()).toBe('Wróć do galerii');
  });

  it('omits the PIN sentence when the event has no PIN', async () => {
    api.event.mockResolvedValue(galleryEvent());
    const { el } = await render();
    expect(el.textContent).toContain('PIN wyłączony · zamykana ręcznie');
    expect(el.textContent).not.toContain('Przekaż PIN osobno');
    expect(el.textContent).toContain('Nowy link unieważni poprzedni link');
  });

  it('asks before rotating the link and rotates after confirmation', async () => {
    api.event.mockResolvedValue(galleryEvent());
    const rotated = galleryEvent({ guestUrl: 'https://example.test/e/NEW999' });
    api.rotateCode.mockImplementation(() => {
      api.event.mockResolvedValue(rotated);
      return Promise.resolve(rotated);
    });
    const { fixture, el } = await render();
    button(el, 'Nowy link')?.click();
    await settle(fixture);
    expect(document.body.textContent).toContain('Utworzyć nowy link?');
    expect(api.rotateCode).not.toHaveBeenCalled();
    const confirm = Array.from(document.body.querySelectorAll('button')).find(
      (b) => b.textContent.trim() === 'Utwórz link',
    );
    confirm?.click();
    await settle(fixture);
    expect(api.rotateCode).toHaveBeenCalledWith('e1');
    expect(snackbar.success).toHaveBeenCalled();
    expect(el.querySelector('input')?.value).toBe(
      'https://example.test/e/NEW999',
    );
  });

  it('shows no link or QR for a closed event', async () => {
    api.event.mockResolvedValue(galleryEvent({ status: 'closed' }));
    const { el } = await render();
    expect(el.querySelector('input')).toBeNull();
    expect(el.querySelector('app-qr')).toBeNull();
    expect(el.textContent).toContain('link i kod QR nie działają');
  });
});
