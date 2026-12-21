import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { PhotoDropApi } from '@fr-tech/photo-drop/data-access';
import type {
  PhotoEventListItemDto,
  PhotoEventPageDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import photoDropPl from '../../i18n/pl.json';
import { EventsPage } from './events-page';

function item(patch: Partial<PhotoEventListItemDto>): PhotoEventListItemDto {
  return {
    id: '3f1c2b3e-0000-4000-8000-000000000001',
    name: 'Wesele Ani i Tomka',
    eventDate: '2026-06-14',
    status: 'active',
    storageStatus: 'active',
    provider: 'google',
    closesAt: null,
    closedAt: null,
    photos: 5,
    guests: 2,
    code: 'ABC123',
    guestUrl: 'https://example.test/g/ABC123',
    hasCover: false,
    ...patch,
  };
}

function page(
  items: PhotoEventListItemDto[],
  counts = { active: items.length, closed: 0, archived: 0 },
): PhotoEventPageDto {
  return { items, nextCursor: null, counts };
}

describe('EventsPage', () => {
  const api = { events: vi.fn(), coverUrl: vi.fn() };

  beforeEach(() => {
    api.events.mockReset();
    api.coverUrl.mockReset();
    api.coverUrl.mockReturnValue('/cover');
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

  async function render(inputs: Record<string, string> = {}) {
    const fixture = TestBed.createComponent(EventsPage);
    for (const [k, v] of Object.entries(inputs))
      fixture.componentRef.setInput(k, v);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el };
  }

  const buttons = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('button'));
  const byText = (el: HTMLElement, text: string) =>
    buttons(el).find((b) => b.textContent.trim() === text);

  it('maps the old closed status to ended and asks the backend for it', async () => {
    api.events.mockResolvedValue(page([item({ status: 'closed' })]));
    const { el } = await render({ status: 'closed' });

    expect(api.events).toHaveBeenCalledWith('ended', '', null);
    expect(byText(el, 'Zakończone')?.getAttribute('aria-pressed')).toBe('true');
    expect(byText(el, 'Wszystkie')?.getAttribute('aria-pressed')).toBe('false');
  });

  it('shows the table with a caption and scoped headers', async () => {
    api.events.mockResolvedValue(page([item({})]));
    const { el } = await render({ view: 'list' });

    expect(el.querySelector('table caption')?.textContent).toBeTruthy();
    expect(el.querySelectorAll('th[scope="col"]').length).toBe(4);
    expect(el.querySelector('th[scope="row"] a')?.textContent).toContain(
      'Wesele Ani i Tomka',
    );
    expect(el.querySelector('ul li a')).not.toBeNull();
  });

  it('writes the status and view to the URL', async () => {
    api.events.mockResolvedValue(page([item({})]));
    const { el } = await render();
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigate');

    byText(el, 'Aktywne')?.click();
    expect(navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: { status: 'active', view: 'cards', q: null },
      }),
    );
    byText(el, 'Lista')?.click();
    expect(navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: { status: 'all', view: 'list', q: null },
      }),
    );
  });

  it('empty result with a phrase: clear changes only the phrase', async () => {
    api.events.mockResolvedValue(
      page([], { active: 1, closed: 0, archived: 0 }),
    );
    const { el } = await render({ status: 'ended', q: 'xyz' });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate');

    byText(el, 'Wyczyść wyszukiwanie')?.click();
    expect(navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: { status: 'ended', view: 'cards', q: null },
      }),
    );
  });

  it('empty result without a phrase: show all changes only the status', async () => {
    api.events.mockResolvedValue(
      page([], { active: 1, closed: 0, archived: 0 }),
    );
    const { el } = await render({ status: 'ended', view: 'list' });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate');

    byText(el, 'Pokaż wszystkie')?.click();
    expect(navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: { status: 'all', view: 'list', q: null },
      }),
    );
  });

  it('first start shows one primary action', async () => {
    api.events.mockResolvedValue(
      page([], { active: 0, closed: 0, archived: 0 }),
    );
    const { el } = await render();

    expect(el.querySelectorAll('a[href$="/new"]').length).toBe(1);
    expect(el.querySelector('input[type="search"]')).toBeNull();
  });

  it('error offers a retry', async () => {
    api.events.mockRejectedValueOnce(new Error('x'));
    api.events.mockResolvedValue(page([item({})]));
    const { fixture, el } = await render();

    expect(el.querySelector('[role="alert"]')).not.toBeNull();
    byText(el, 'Ponów')?.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(api.events).toHaveBeenCalledTimes(2);
  });
});
