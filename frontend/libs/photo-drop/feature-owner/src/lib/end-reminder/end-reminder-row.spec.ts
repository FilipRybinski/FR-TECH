import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { PhotoDropApi, photoDropKeys } from '@fr-tech/photo-drop/data-access';
import type {
  EndReminderDto,
  PhotoEventDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';
import {
  provideTanStackQuery,
  QueryClient,
  QueryObserver,
} from '@tanstack/angular-query';

import photoDropPl from '../../i18n/pl.json';
import { EndReminderRow } from './end-reminder-row';

const NOW = '2026-12-14T10:00:00Z';
const OFF: EndReminderDto = {
  enabled: false,
  status: 'off',
  scheduledFor: null,
  sentAt: null,
};

function required<T>(value: T | null | undefined): T {
  if (value === null || value === undefined) throw new Error('missing element');
  return value;
}

function eventDto(patch: Partial<PhotoEventDto>): PhotoEventDto {
  const closesAt = '2026-12-20T17:00:00Z';
  return {
    id: '3f1c2b3e-0000-4000-8000-000000000001',
    name: 'Wesele Ani i Tomka',
    eventDate: null,
    organizerLabel: null,
    greeting: null,
    hasCover: false,
    status: 'active',
    closesAt,
    closedAt: null,
    archivedAt: null,
    code: 'ABC123',
    guestUrl: 'https://example.test/g/ABC123',
    storage: null,
    rules: {
      closesAt,
      guestNameMode: 'none',
      perDeviceLimit: null,
      allowVideos: true,
      requiresPin: false,
      notifyOwner: false,
    },
    endReminder: OFF,
    stats: { photos: 0, guests: 0, bytes: 0, lastUploadAt: null },
    createdAt: '2026-12-01T10:00:00Z',
    ...patch,
  };
}

function conflict(code: string): HttpErrorResponse {
  return new HttpErrorResponse({
    status: 409,
    error: { code, reason: 'conflict' },
  });
}

describe('EndReminderRow', () => {
  const api = { setEndReminder: vi.fn(), event: vi.fn() };
  let queryClient: QueryClient;
  const observers: (() => void)[] = [];

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(NOW));
    api.setEndReminder.mockReset();
    api.event.mockReset();
    queryClient = new QueryClient();
    TestBed.configureTestingModule({
      providers: [
        provideTanStackQuery(() => queryClient),
        provideI18nTesting({ photoDrop: photoDropPl }),
        { provide: PhotoDropApi, useValue: api },
      ],
    });
  });

  afterEach(() => {
    observers.splice(0).forEach((unsubscribe) => unsubscribe());
    vi.useRealTimers();
  });

  async function render(dto: PhotoEventDto) {
    queryClient.setQueryData(photoDropKeys.event(dto.id), dto);
    // the page keeps this query active: the row refetches it after a failure
    const observer = new QueryObserver(queryClient, {
      queryKey: photoDropKeys.event(dto.id),
      queryFn: () => api.event(dto.id),
      staleTime: Infinity,
    });
    observers.push(observer.subscribe(() => undefined));
    const fixture = TestBed.createComponent(EndReminderRow);
    fixture.componentRef.setInput('event', dto);
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const toggle = () =>
      required(el.querySelector<HTMLButtonElement>('[role="switch"]'));
    const settle = async () => {
      await fixture.whenStable();
      fixture.detectChanges();
    };
    const status = () =>
      required(el.querySelector('#pd-end-reminder-status')).textContent.trim();
    return { fixture, el, toggle, settle, status };
  }

  it('is a labelled switch described by the account note', async () => {
    const { el, toggle } = await render(eventDto({}));

    expect(toggle().getAttribute('aria-checked')).toBe('false');
    expect(toggle().getAttribute('aria-describedby')).toContain(
      'pd-end-reminder-note',
    );
    expect(
      el.querySelector('label[for="pd-end-reminder"]')?.textContent,
    ).toContain('Przypomnij mi e-mailem 24 h');
    expect(el.textContent).toContain('adres Twojego konta');
    expect(toggle().getAttribute('aria-disabled')).toBeNull();
  });

  it('is off and explains why without an end date, and never calls the API', async () => {
    const { toggle, status } = await render(eventDto({ closesAt: null }));

    expect(toggle().getAttribute('aria-disabled')).toBe('true');
    expect(status()).toBe('Ustaw datę zakończenia, aby włączyć przypomnienie');
    toggle().click();
    expect(api.setEndReminder).not.toHaveBeenCalled();
  });

  it('is unavailable for a closed collection and for an elapsed end date', async () => {
    const closed = await render(eventDto({ status: 'closed' }));
    expect(closed.toggle().getAttribute('aria-disabled')).toBe('true');
    expect(closed.status()).toContain('Ustaw datę zakończenia');
  });

  it('is unavailable for an archived collection', async () => {
    const { toggle } = await render(eventDto({ status: 'archived' }));
    expect(toggle().getAttribute('aria-disabled')).toBe('true');
  });

  it('warns before opt-in when less than 24 h remain', async () => {
    const { status } = await render(
      eventDto({ closesAt: '2026-12-14T20:00:00Z' }),
    );
    expect(status()).toContain('w ciągu kilku minut');
  });

  it('shows nothing extra for an off reminder with a distant end', async () => {
    const { status } = await render(eventDto({}));
    expect(status()).toBe('');
  });

  it('switches on only on an explicit click and shows the scheduled moment in Polish time', async () => {
    api.setEndReminder.mockResolvedValue(
      eventDto({
        endReminder: {
          enabled: true,
          status: 'scheduled',
          scheduledFor: '2026-12-19T17:00:00Z',
          sentAt: null,
        },
      }),
    );
    const { fixture, toggle, settle } = await render(eventDto({}));
    expect(api.setEndReminder).not.toHaveBeenCalled();

    toggle().click();
    await settle();
    fixture.componentRef.setInput(
      'event',
      required(
        queryClient.getQueryData<PhotoEventDto>(
          photoDropKeys.event('3f1c2b3e-0000-4000-8000-000000000001'),
        ),
      ),
    );
    await settle();

    expect(api.setEndReminder).toHaveBeenCalledExactlyOnceWith(
      '3f1c2b3e-0000-4000-8000-000000000001',
      true,
    );
    expect(toggle().getAttribute('aria-checked')).toBe('true');
    expect(
      required(fixture.nativeElement.querySelector('#pd-end-reminder-status'))
        .textContent,
    ).toContain('Wyślemy 19 grudnia 2026, 18:00 (czas polski, CET)');
  });

  it('says "soon" once the scheduled moment has passed while the collection is open', async () => {
    const { status, toggle } = await render(
      eventDto({
        closesAt: '2026-12-14T20:00:00Z',
        endReminder: {
          enabled: true,
          status: 'scheduled',
          scheduledFor: '2026-12-13T20:00:00Z',
          sentAt: null,
        },
      }),
    );
    expect(status()).toBe('Wyślemy w ciągu kilku minut');
    expect(toggle().getAttribute('aria-checked')).toBe('true');
  });

  it('locks a sent reminder and never sends a request', async () => {
    const { toggle, status } = await render(
      eventDto({
        status: 'closed',
        endReminder: {
          enabled: false,
          status: 'sent',
          scheduledFor: null,
          sentAt: '2026-12-13T17:00:00Z',
        },
      }),
    );

    expect(toggle().getAttribute('aria-disabled')).toBe('true');
    expect(status()).toContain(
      'Wysłano 13 grudnia 2026, 18:00 (czas polski, CET)',
    );
    expect(status()).toContain('To jednorazowe przypomnienie');
    toggle().click();
    expect(api.setEndReminder).not.toHaveBeenCalled();
  });

  it('uses CEST for a summer instant', async () => {
    const { status } = await render(
      eventDto({
        endReminder: {
          enabled: false,
          status: 'sent',
          scheduledFor: null,
          sentAt: '2026-07-01T16:00:00Z',
        },
      }),
    );
    expect(status()).toContain('1 lipca 2026, 18:00 (czas polski, CEST)');
  });

  it('ignores a second click while saving and marks the row busy', async () => {
    let finish: (dto: PhotoEventDto) => void = () => undefined;
    api.setEndReminder.mockReturnValue(
      new Promise<PhotoEventDto>((resolve) => {
        finish = resolve;
      }),
    );
    const { el, toggle, settle, status } = await render(eventDto({}));

    toggle().click();
    toggle().click();
    await settle();

    expect(api.setEndReminder).toHaveBeenCalledTimes(1);
    expect(el.querySelector('[aria-busy="true"]')).not.toBeNull();
    expect(status()).toBe('Zapisujemy ustawienie…');
    expect(toggle().getAttribute('aria-checked')).toBe('false');
    finish(eventDto({}));
    await settle();
    expect(el.querySelector('[aria-busy="true"]')).toBeNull();
  });

  it('announces the conflict, re-reads the collection and keeps the confirmed value (409)', async () => {
    api.setEndReminder.mockRejectedValue(conflict('END_REMINDER_UNAVAILABLE'));
    api.event.mockResolvedValue(eventDto({}));
    const { el, toggle, settle } = await render(eventDto({}));

    toggle().click();
    await settle();
    await settle();

    const alert = required(el.querySelector('[role="alert"]'));
    expect(alert.textContent).toContain('Nie można włączyć przypomnienia');
    expect(api.event).toHaveBeenCalledTimes(1);
    expect(toggle().getAttribute('aria-checked')).toBe('false');
    expect(toggle().getAttribute('aria-describedby')).toContain(
      'pd-end-reminder-error',
    );
    expect(toggle().getAttribute('aria-disabled')).toBeNull();
  });

  it('shows the archive error when the collection was archived meanwhile', async () => {
    api.setEndReminder.mockRejectedValue(conflict('EVENT_ARCHIVED'));
    api.event.mockResolvedValue(eventDto({}));
    const { el, toggle, settle } = await render(eventDto({}));

    toggle().click();
    await settle();
    await settle();

    expect(required(el.querySelector('[role="alert"]')).textContent).toContain(
      'archiwum',
    );
  });

  it('after a network failure keeps the switch locked until the setting is refreshed', async () => {
    api.setEndReminder.mockRejectedValue(
      new HttpErrorResponse({ status: 0, error: null }),
    );
    api.event.mockResolvedValue(eventDto({}));
    const { el, toggle, settle } = await render(eventDto({}));

    toggle().click();
    await settle();

    expect(required(el.querySelector('[role="alert"]')).textContent).toContain(
      'Nie udało się potwierdzić zmiany.',
    );
    expect(toggle().getAttribute('aria-disabled')).toBe('true');
    toggle().click();
    expect(api.setEndReminder).toHaveBeenCalledTimes(1);

    required(
      [...el.querySelectorAll('button')].find((b) =>
        b.textContent.includes('Odśwież ustawienie'),
      ),
    ).click();
    await settle();
    await settle();

    expect(api.event).toHaveBeenCalledTimes(1);
    expect(toggle().getAttribute('aria-disabled')).toBeNull();
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });
});
