import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  type TestRequest,
} from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { type ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthStore } from '@myapp/auth/data-access';
import type { NotificationDto } from '@myapp/shared/util-api-contracts/notification/types';
import { SnackbarStore } from '@myapp/shared/state';
import { provideI18nTesting } from '@myapp/shared/util-i18n/testing';
import { provideTanStackQuery, QueryClient } from '@tanstack/angular-query';

import inboxPl from '../../i18n/pl.json';
import { InboxPage } from './inbox-page';

const id = (n: number) => `0d6a0c1e-0000-4000-8000-00000000000${n}`;

const item = (
  n: number,
  read = false,
  createdAt = `2026-12-1${n}T10:06:00Z`,
): NotificationDto => ({
  id: id(n),
  type: 'admin',
  audience: 'user',
  label: 'Administrator',
  title: `Tytuł ${n}`,
  text: `Treść ${n}\nDruga linia`,
  createdAt,
  read,
  link: null,
});

const NO_CONTENT = { status: 204, statusText: 'No Content' };
const settle = () => new Promise((resolve) => setTimeout(resolve));

async function setup() {
  const status = signal<'authenticated'>('authenticated');
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideTanStackQuery(
        () =>
          new QueryClient({ defaultOptions: { queries: { retry: false } } }),
      ),
      provideI18nTesting({ inbox: inboxPl }),
      {
        provide: AuthStore,
        useValue: { status, isAuthenticated: () => true },
      },
    ],
  });
  const http = TestBed.inject(HttpTestingController);
  const fixture = TestBed.createComponent(InboxPage);
  const el: HTMLElement = fixture.nativeElement;

  /** Answers the bell's own background requests (the page shares its store). */
  const flushBell = () => {
    http
      .match((r) => r.url === '/Notification')
      .forEach((r) => r.flush({ items: [], nextCursor: null }));
    http
      .match((r) => r.url === '/Notification/unread-count')
      .forEach((r) => r.flush({ count: 3 }));
  };
  const inboxRequest = (status: 'all' | 'unread'): TestRequest => {
    flushBell();
    return http.expectOne(
      (r) =>
        r.url === '/Notification/inbox' && r.params.get('status') === status,
    );
  };
  const render = async (f: ComponentFixture<InboxPage> = fixture) => {
    await settle();
    await f.whenStable();
  };
  const cards = () => [...el.querySelectorAll<HTMLElement>('[data-inbox-id]')];
  const button = (text: string) =>
    [...el.querySelectorAll<HTMLButtonElement>('button')].find((b) =>
      b.textContent?.includes(text),
    );

  fixture.detectChanges();
  await settle();
  return { fixture, el, http, inboxRequest, render, cards, button, flushBell };
}

describe('InboxPage', () => {
  it('shows a skeleton while loading', async () => {
    const { el } = await setup();
    expect(el.querySelector('app-skeleton-list')).not.toBeNull();
    expect(el.querySelector('h1')?.textContent).toContain(
      'Skrzynka powiadomień',
    );
  });

  it('lists messages in the order of the server with date, full text and an unread marker', async () => {
    const { el, inboxRequest, render, cards } = await setup();
    inboxRequest('all').flush({
      items: [item(2), item(1, true)],
      nextCursor: null,
    });
    await render();

    expect(cards().map((c) => c.getAttribute('data-inbox-id'))).toEqual([
      id(2),
      id(1),
    ]);
    const [first, second] = cards();
    expect(first.textContent).toContain('Tytuł 2');
    expect(first.textContent).toContain('Treść 2');
    expect(first.textContent).toContain('Druga linia');
    expect(first.querySelector('time')?.getAttribute('datetime')).toBe(
      '2026-12-12T10:06:00Z',
    );
    expect(first.querySelector('time')?.textContent?.trim()).toMatch(
      /^12 gru 2026, \d{2}:\d{2}$/,
    );
    expect(first.textContent).toContain('Nieprzeczytane');
    expect(first.querySelector('button')?.getAttribute('aria-label')).toBe(
      'Oznacz jako przeczytane: Tytuł 2',
    );
    // A read message has neither the marker nor the button.
    expect(second.textContent).not.toContain('Nieprzeczytane');
    expect(second.querySelector('button')).toBeNull();
    expect(el.querySelectorAll('[aria-pressed="true"]')).toHaveLength(1);
  });

  it('names the kind of every item in words: update, announcement, administrator message', async () => {
    const { inboxRequest, render, cards } = await setup();
    inboxRequest('all').flush({
      items: [
        {
          ...item(3),
          type: 'update',
          audience: 'public',
          label: 'Aktualizacja',
        },
        { ...item(2), type: 'admin', audience: 'public' },
        { ...item(1), type: 'admin', audience: 'user' },
      ],
      nextCursor: null,
    });
    await render();

    const badges = cards().map((c) => {
      const badge = c.querySelector('[data-inbox-kind]');
      return [
        badge?.getAttribute('data-inbox-kind'),
        badge?.textContent?.trim(),
      ];
    });
    expect(badges).toEqual([
      ['update', 'Aktualizacja'],
      ['announcement', 'Ogłoszenie'],
      ['message', 'Wiadomość od administratora'],
    ]);
    // The icon is decoration: the kind is always readable as text.
    expect(
      cards()[0]
        .querySelector('[data-inbox-kind] ng-icon')
        ?.getAttribute('aria-hidden'),
    ).toBe('true');
  });

  it('switches to the unread view with its own request', async () => {
    const { inboxRequest, render, button, cards } = await setup();
    inboxRequest('all').flush({
      items: [item(2), item(1, true)],
      nextCursor: null,
    });
    await render();

    button('Nieprzeczytane')?.click();
    await settle();
    inboxRequest('unread').flush({ items: [item(2)], nextCursor: null });
    await render();
    expect(cards()).toHaveLength(1);
    expect(button('Nieprzeczytane')?.getAttribute('aria-pressed')).toBe('true');
    expect(button('Wszystkie')?.getAttribute('aria-pressed')).toBe('false');
  });

  it('marks as read in "Wszystkie": the marker and button go, the card keeps focus', async () => {
    const { http, inboxRequest, render, cards, el, flushBell } = await setup();
    inboxRequest('all').flush({ items: [item(2), item(1)], nextCursor: null });
    await render();

    el.querySelector<HTMLButtonElement>(
      `[data-inbox-action="${id(2)}"]`,
    )?.click();
    await settle();
    flushBell();
    const req = http.expectOne(`/Notification/${id(2)}/read`);
    expect(req.request.method).toBe('POST');
    req.flush(null, NO_CONTENT);
    await render();

    const [first] = cards();
    expect(first.textContent).not.toContain('Nieprzeczytane');
    expect(first.querySelector('button')).toBeNull();
    expect(el.querySelector('[role="status"]')?.textContent).toContain(
      'Oznaczono jako przeczytane',
    );
    expect(document.activeElement).toBe(first);
  });

  it('marks as read in "Nieprzeczytane": the item disappears and focus moves to the next one', async () => {
    const { http, inboxRequest, render, button, cards, el, flushBell } =
      await setup();
    inboxRequest('all').flush({ items: [item(2), item(1)], nextCursor: null });
    await render();
    button('Nieprzeczytane')?.click();
    await settle();
    inboxRequest('unread').flush({
      items: [item(2), item(1)],
      nextCursor: null,
    });
    await render();

    document.body.appendChild(el);
    el.querySelector<HTMLButtonElement>(
      `[data-inbox-action="${id(2)}"]`,
    )?.click();
    await settle();
    flushBell();
    http.expectOne(`/Notification/${id(2)}/read`).flush(null, NO_CONTENT);
    await render();

    expect(cards().map((c) => c.getAttribute('data-inbox-id'))).toEqual([
      id(1),
    ]);
    expect(document.activeElement?.getAttribute('data-inbox-action')).toBe(
      id(1),
    );
    el.remove();
  });

  it('moves focus to the heading when the last unread message was marked', async () => {
    const { http, inboxRequest, render, button, el, flushBell } = await setup();
    inboxRequest('all').flush({ items: [item(2)], nextCursor: null });
    await render();
    button('Nieprzeczytane')?.click();
    await settle();
    inboxRequest('unread').flush({ items: [item(2)], nextCursor: null });
    await render();

    document.body.appendChild(el);
    el.querySelector<HTMLButtonElement>(
      `[data-inbox-action="${id(2)}"]`,
    )?.click();
    await settle();
    flushBell();
    http.expectOne(`/Notification/${id(2)}/read`).flush(null, NO_CONTENT);
    await render();

    expect(document.activeElement).toBe(el.querySelector('h1'));
    expect(el.textContent).toContain('Wszystko przeczytane');
    el.remove();
  });

  it('shows the error snackbar and keeps the message unread when marking fails', async () => {
    const { http, inboxRequest, render, cards, el, flushBell } = await setup();
    const snackbar = vi.spyOn(TestBed.inject(SnackbarStore), 'error');
    inboxRequest('all').flush({ items: [item(2)], nextCursor: null });
    await render();

    el.querySelector<HTMLButtonElement>(
      `[data-inbox-action="${id(2)}"]`,
    )?.click();
    await settle();
    flushBell();
    http
      .expectOne(`/Notification/${id(2)}/read`)
      .flush(null, { status: 500, statusText: 'Error' });
    await render();

    expect(snackbar).toHaveBeenCalledWith('Nie udało się oznaczyć komunikatu.');
    expect(cards()[0].textContent).toContain('Nieprzeczytane');
    expect(cards()[0].querySelector('button')).not.toBeNull();
  });

  it('shows the empty state of "Wszystkie"', async () => {
    const { el, inboxRequest, render } = await setup();
    inboxRequest('all').flush({ items: [], nextCursor: null });
    await render();
    expect(el.textContent).toContain('Nie masz jeszcze komunikatów');
    expect(el.textContent).toContain(
      'Ogłoszenia, aktualizacje i wiadomości od administratora pojawią się tutaj.',
    );
  });

  it('shows the empty state of "Nieprzeczytane" with a way back to "Wszystkie"', async () => {
    const { fixture, el, inboxRequest, render, button } = await setup();
    inboxRequest('all').flush({ items: [item(1, true)], nextCursor: null });
    await render();
    button('Nieprzeczytane')?.click();
    await settle();
    inboxRequest('unread').flush({ items: [], nextCursor: null });
    await render();
    expect(el.textContent).toContain('Wszystko przeczytane');
    expect(el.textContent).toContain('Nie masz nieprzeczytanych komunikatów.');

    button('Pokaż wszystkie')?.click();
    // The cached "all" view is shown again and refetched in the background.
    await settle();
    fixture.detectChanges();
    expect(button('Wszystkie')?.getAttribute('aria-pressed')).toBe('true');
  });

  it('shows a load error as an alert and retries', async () => {
    const { el, inboxRequest, render, button } = await setup();
    inboxRequest('all').flush(null, { status: 500, statusText: 'Error' });
    await render();
    const alert = el.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Nie udało się wczytać komunikatów.');

    button('Spróbuj ponownie')?.click();
    await settle();
    inboxRequest('all').flush({ items: [item(1)], nextCursor: null });
    await render();
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.textContent).toContain('Tytuł 1');
  });

  it('loads older messages with the cursor ("Pokaż starsze")', async () => {
    const { fixture, http, el, inboxRequest, render, button, cards } =
      await setup();
    inboxRequest('all').flush({ items: [item(2)], nextCursor: 'CUR' });
    await render();

    button('Pokaż starsze')?.click();
    await settle();
    const more = http.expectOne(
      (r) =>
        r.url === '/Notification/inbox' && r.params.get('cursor') === 'CUR',
    );
    fixture.detectChanges();
    expect(button('Ładowanie…')?.disabled).toBe(true);
    more.flush({ items: [item(1)], nextCursor: null });
    await render();
    expect(cards()).toHaveLength(2);
    expect(button('Pokaż starsze')).toBeUndefined();
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });
});
