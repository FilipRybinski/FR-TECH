import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  type TestRequest,
} from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { type ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthStore } from '@fr-tech/auth/data-access';
import type { NotificationDto } from '@fr-tech/shared/util-api-contracts/notification/types';
import { SnackbarStore } from '@fr-tech/shared/state';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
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
    expect(el.querySelector('[data-inbox-skeleton]')).not.toBeNull();
    // The placeholder has the shape of a card (badge, title, text, two actions).
    expect(el.querySelectorAll('[data-inbox-skeleton] li')).toHaveLength(4);
    expect(el.querySelector('[data-inbox-skeleton]')?.textContent).toContain(
      'Ładowanie komunikatów…',
    );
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
    expect(
      first.querySelector('[data-inbox-action]')?.getAttribute('aria-label'),
    ).toBe('Oznacz jako przeczytane: Tytuł 2');
    expect(
      first.querySelector('[data-inbox-delete]')?.getAttribute('aria-label'),
    ).toBe('Usuń: Tytuł 2');
    // The action is named by a visible label (no tooltip): the icon is decoration.
    const expectedLabel = {
      '[data-inbox-action]': 'Oznacz jako przeczytane',
      '[data-inbox-delete]': 'Usuń',
    };
    for (const [selector, label] of Object.entries(expectedLabel)) {
      const button = first.querySelector(selector);
      expect(
        button?.querySelector('ng-icon')?.getAttribute('aria-hidden'),
      ).toBe('true');
      expect(button?.textContent?.trim()).toBe(label);
      expect(button?.className).toContain('min-h-11');
      // The visible text is part of the accessible name (WCAG 2.5.3).
      expect(button?.getAttribute('aria-label')).toContain(label);
    }
    expect(first.querySelector('[role="tooltip"]')).toBeNull();
    // A read message has neither the marker nor the eye button, but says it is read.
    expect(second.textContent).not.toContain('Nieprzeczytane');
    expect(second.querySelector('[data-inbox-action]')).toBeNull();
    expect(second.querySelector('[data-inbox-read]')?.textContent).toContain(
      'Przeczytane',
    );
    expect(second.querySelector('[data-inbox-delete]')).not.toBeNull();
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
      ['message', 'Wiadomość'],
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
    expect(first.querySelector('[data-inbox-action]')).toBeNull();
    expect(first.querySelector('[data-inbox-read]')).not.toBeNull();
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
    expect(cards()[0].querySelector('[data-inbox-action]')).not.toBeNull();
    // The rolled-back card gets its button back, with the focus.
    await settle();
    expect(document.activeElement?.getAttribute('data-inbox-action')).toBe(
      id(2),
    );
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
  it('keeps "Pokaż starsze" and does not claim "Wszystko przeczytane" while older unread messages exist', async () => {
    const { http, inboxRequest, render, button, el, flushBell } = await setup();
    inboxRequest('all').flush({ items: [item(2)], nextCursor: null });
    await render();
    button('Nieprzeczytane')?.click();
    await settle();
    inboxRequest('unread').flush({ items: [item(2)], nextCursor: 'CUR' });
    await render();

    el.querySelector<HTMLButtonElement>(
      `[data-inbox-action="${id(2)}"]`,
    )?.click();
    await settle();
    flushBell();
    http.expectOne(`/Notification/${id(2)}/read`).flush(null, NO_CONTENT);
    await settle();

    // The empty view fetches the next page by itself (no dead end).
    const more = http.expectOne(
      (r) =>
        r.url === '/Notification/inbox' && r.params.get('cursor') === 'CUR',
    );
    expect(el.textContent).not.toContain('Wszystko przeczytane');
    more.flush({ items: [item(1)], nextCursor: null });
    await render();
    expect(el.textContent).toContain('Tytuł 1');
    expect(el.textContent).not.toContain('Wszystko przeczytane');
  });

  it('does not loop when fetching the next page of an empty unread view fails', async () => {
    const { http, inboxRequest, render, button, el, flushBell } = await setup();
    inboxRequest('all').flush({ items: [item(2)], nextCursor: null });
    await render();
    button('Nieprzeczytane')?.click();
    await settle();
    inboxRequest('unread').flush({ items: [item(2)], nextCursor: 'CUR' });
    await render();
    el.querySelector<HTMLButtonElement>(
      `[data-inbox-action="${id(2)}"]`,
    )?.click();
    await settle();
    flushBell();
    http.expectOne(`/Notification/${id(2)}/read`).flush(null, NO_CONTENT);
    await settle();
    http
      .expectOne((r) => r.params.get('cursor') === 'CUR')
      .flush(null, { status: 500, statusText: 'Error' });
    await render();
    await settle();

    http.expectNone((r) => r.url === '/Notification/inbox');
    expect(el.textContent).not.toContain('Wszystko przeczytane');
    expect(button('Spróbuj ponownie')).toBeDefined();
  });

  it('deletes a card for this account: it goes at once, "Usunięto. Cofnij" appears, focus moves to the next card', async () => {
    const { http, inboxRequest, render, cards, el, flushBell } = await setup();
    inboxRequest('all').flush({
      items: [item(3), item(2), item(1, true)],
      nextCursor: null,
    });
    await render();

    el.querySelector<HTMLButtonElement>(
      `[data-inbox-delete="${id(3)}"]`,
    )?.click();
    await settle();
    flushBell();
    const req = http.expectOne(`/Notification/${id(3)}`);
    expect(req.request.method).toBe('DELETE');
    // Focus is already on the next card before the answer arrives.
    expect(document.activeElement?.getAttribute('data-inbox-action')).toBe(
      id(2),
    );
    req.flush(null, NO_CONTENT);
    await render();

    expect(cards().map((c) => c.getAttribute('data-inbox-id'))).toEqual([
      id(2),
      id(1),
    ]);
    const bar = el.querySelector('[data-inbox-undo]');
    expect(bar?.textContent).toContain('Usunięto.');
    expect(bar?.querySelector('button')?.textContent).toContain('Cofnij');
    expect(bar?.parentElement?.getAttribute('aria-live')).toBe('polite');
    expect(document.activeElement?.getAttribute('data-inbox-action')).toBe(
      id(2),
    );
  });

  it('moves focus to the previous card when the last one is deleted, to the heading when none is left', async () => {
    const { http, inboxRequest, render, el, flushBell } = await setup();
    inboxRequest('all').flush({
      items: [item(2, true), item(1, true)],
      nextCursor: null,
    });
    await render();

    el.querySelector<HTMLButtonElement>(
      `[data-inbox-delete="${id(1)}"]`,
    )?.click();
    await settle();
    flushBell();
    expect(document.activeElement?.getAttribute('data-inbox-id')).toBe(id(2));
    http.expectOne(`/Notification/${id(1)}`).flush(null, NO_CONTENT);
    await render();

    el.querySelector<HTMLButtonElement>(
      `[data-inbox-delete="${id(2)}"]`,
    )?.click();
    await settle();
    expect(document.activeElement).toBe(el.querySelector('h1'));
    http.expectOne(`/Notification/${id(2)}`).flush(null, NO_CONTENT);
    await render();
  });

  it('"Cofnij" restores the card in its place and focuses it', async () => {
    const { http, inboxRequest, render, cards, el, flushBell } = await setup();
    inboxRequest('all').flush({ items: [item(3), item(2)], nextCursor: null });
    await render();
    el.querySelector<HTMLButtonElement>(
      `[data-inbox-delete="${id(3)}"]`,
    )?.click();
    await settle();
    flushBell();
    http.expectOne(`/Notification/${id(3)}`).flush(null, NO_CONTENT);
    await render();
    expect(cards()).toHaveLength(1);

    el.querySelector<HTMLButtonElement>('[data-inbox-undo] button')?.click();
    await settle();
    const restore = http.expectOne(`/Notification/${id(3)}/restore`);
    expect(restore.request.method).toBe('POST');
    restore.flush(null, NO_CONTENT);
    await settle();
    flushBell();
    inboxRequest('all').flush({ items: [item(3), item(2)], nextCursor: null });
    await render();
    await settle();

    expect(cards().map((c) => c.getAttribute('data-inbox-id'))).toEqual([
      id(3),
      id(2),
    ]);
    expect(el.querySelector('[data-inbox-undo]')).toBeNull();
    expect(document.activeElement?.getAttribute('data-inbox-id')).toBe(id(3));
  });

  it('puts the card back, shows the error snackbar and refocuses the delete button when deleting fails', async () => {
    const { http, inboxRequest, render, cards, el, flushBell } = await setup();
    const snackbar = vi.spyOn(TestBed.inject(SnackbarStore), 'error');
    inboxRequest('all').flush({ items: [item(2), item(1)], nextCursor: null });
    await render();

    el.querySelector<HTMLButtonElement>(
      `[data-inbox-delete="${id(2)}"]`,
    )?.click();
    await settle();
    flushBell();
    http
      .expectOne(`/Notification/${id(2)}`)
      .flush(null, { status: 500, statusText: 'Error' });
    await render();
    await settle();

    expect(snackbar).toHaveBeenCalledWith('Nie udało się usunąć komunikatu.');
    expect(cards()).toHaveLength(2);
    expect(el.querySelector('[data-inbox-undo]')).toBeNull();
    expect(document.activeElement?.getAttribute('data-inbox-delete')).toBe(
      id(2),
    );
  });

  it('"Cofnij" goes away by itself after a few seconds', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const { http, inboxRequest, render, el, flushBell } = await setup();
      inboxRequest('all').flush({ items: [item(2)], nextCursor: null });
      await render();
      el.querySelector<HTMLButtonElement>(
        `[data-inbox-delete="${id(2)}"]`,
      )?.click();
      await vi.advanceTimersByTimeAsync(10);
      flushBell();
      http.expectOne(`/Notification/${id(2)}`).flush(null, NO_CONTENT);
      await vi.advanceTimersByTimeAsync(50);
      TestBed.inject(ApplicationRef).tick();
      expect(el.querySelector('[data-inbox-undo]')).not.toBeNull();

      await vi.advanceTimersByTimeAsync(10_500);
      TestBed.inject(ApplicationRef).tick();
      expect(el.querySelector('[data-inbox-undo]')).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('keeps "Cofnij" on screen until the server answers, then removes it', async () => {
    const { http, inboxRequest, render, el, flushBell } = await setup();
    inboxRequest('all').flush({ items: [item(3), item(2)], nextCursor: null });
    await render();
    el.querySelector<HTMLButtonElement>(
      `[data-inbox-delete="${id(3)}"]`,
    )?.click();
    await settle();
    flushBell();
    http.expectOne(`/Notification/${id(3)}`).flush(null, NO_CONTENT);
    await render();

    const button = el.querySelector<HTMLButtonElement>(
      '[data-inbox-undo] button',
    );
    button?.click();
    await settle();
    const restore = http.expectOne(`/Notification/${id(3)}/restore`);
    // The request is running: the same button is still there, busy.
    expect(el.querySelector('[data-inbox-undo] button')).toBe(button);
    expect(button?.getAttribute('aria-busy')).toBe('true');
    // A second press sends nothing more.
    button?.click();
    await settle();
    http.expectNone(`/Notification/${id(3)}/restore`);

    restore.flush(null, NO_CONTENT);
    await settle();
    flushBell();
    inboxRequest('all').flush({ items: [item(3), item(2)], nextCursor: null });
    await render();
    expect(el.querySelector('[data-inbox-undo]')).toBeNull();
    // The focus search after an undo ends before the test does.
    await new Promise((resolve) => setTimeout(resolve, 500));
  });

  it('keeps "Cofnij" and its focus when undoing fails, so it can be tried again', async () => {
    const { http, inboxRequest, render, el, flushBell } = await setup();
    inboxRequest('all').flush({ items: [item(3), item(2)], nextCursor: null });
    await render();
    el.querySelector<HTMLButtonElement>(
      `[data-inbox-delete="${id(3)}"]`,
    )?.click();
    await settle();
    flushBell();
    http.expectOne(`/Notification/${id(3)}`).flush(null, NO_CONTENT);
    await render();

    const button = el.querySelector<HTMLButtonElement>(
      '[data-inbox-undo] button',
    );
    button?.focus();
    button?.click();
    await settle();
    http
      .expectOne(`/Notification/${id(3)}/restore`)
      .flush(null, { status: 500, statusText: 'Error' });
    await settle();
    flushBell();
    inboxRequest('all').flush({ items: [item(2)], nextCursor: null });
    await render();
    await settle();

    expect(el.querySelector('[data-inbox-undo] button')).toBe(button);
    expect(button?.getAttribute('aria-busy')).toBe('false');
    expect(document.activeElement).toBe(button);

    // Second try works.
    button?.click();
    await settle();
    http.expectOne(`/Notification/${id(3)}/restore`).flush(null, NO_CONTENT);
    await settle();
    flushBell();
    inboxRequest('all').flush({ items: [item(3), item(2)], nextCursor: null });
    await render();
    expect(el.querySelector('[data-inbox-undo]')).toBeNull();
    // The focus search after an undo ends before the test does.
    await new Promise((resolve) => setTimeout(resolve, 500));
  });

  it('counts the time of "Cofnij" down only while neither the pointer nor the focus is on it, and keeps what is left', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const { http, inboxRequest, render, el, flushBell } = await setup();
      inboxRequest('all').flush({ items: [item(2)], nextCursor: null });
      await render();
      el.querySelector<HTMLButtonElement>(
        `[data-inbox-delete="${id(2)}"]`,
      )?.click();
      await vi.advanceTimersByTimeAsync(10);
      flushBell();
      http.expectOne(`/Notification/${id(2)}`).flush(null, NO_CONTENT);
      await vi.advanceTimersByTimeAsync(50);
      const app = TestBed.inject(ApplicationRef);
      app.tick();
      const bar = () => el.querySelector<HTMLElement>('[data-inbox-undo]');
      expect(bar()).not.toBeNull();

      // Hover, then focus. Once hover leaves, focus alone keeps the bar open.
      await vi.advanceTimersByTimeAsync(8_000);
      bar()?.dispatchEvent(new MouseEvent('mouseover'));
      bar()?.dispatchEvent(new Event('mouseenter'));
      bar()?.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
      await vi.advanceTimersByTimeAsync(30_000);
      bar()?.dispatchEvent(new Event('mouseleave'));
      await vi.advanceTimersByTimeAsync(30_000);
      app.tick();
      expect(bar()).not.toBeNull();

      // Focus leaves too: about 2 s were left.
      bar()?.dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
      await vi.advanceTimersByTimeAsync(1_000);
      app.tick();
      expect(bar()).not.toBeNull();
      await vi.advanceTimersByTimeAsync(1_500);
      app.tick();
      expect(bar()).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });
});
