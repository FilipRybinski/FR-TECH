import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import {
  CloudUpload,
  PhotoDropPublicApi,
} from '@fr-tech/photo-drop/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import guestPl from '../../i18n/pl.json';
import { GuestPage } from './guest-page';
import type { GuestEventDto } from '@fr-tech/shared/util-api-contracts/photodrop/types';

const event: GuestEventDto = {
  name: 'Wesele Ani i Tomka',
  eventDate: '2026-12-12',
  organizerLabel: 'Ania i Tomek',
  greeting: 'Dziękujemy!',
  hasCover: false,
  guestNameMode: 'optional',
  requiresPin: false,
  limits: {
    perDevice: 50,
    maxPhotoBytes: 1000,
    maxVideoBytes: null,
    accept: ['image/*'],
  },
  closesAt: null,
};

function setup(answer: () => Promise<GuestEventDto>) {
  const api = {
    event: vi.fn(answer),
    device: vi.fn(async () => ({ uploadedCount: 0, remaining: 50 })),
    pin: vi.fn(async () => 'token'),
    coverUrl: () => '/cover',
    start: vi.fn(),
    chunk: vi.fn(),
    progress: vi.fn(),
    complete: vi.fn(),
    abort: vi.fn(),
  };
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideI18nTesting({ guest: guestPl }),
      { provide: PhotoDropPublicApi, useValue: api },
      { provide: CloudUpload, useValue: { put: vi.fn(), query: vi.fn() } },
    ],
  });
  const fixture = TestBed.createComponent(GuestPage);
  fixture.componentRef.setInput('code', 'ABC123');
  return { api, fixture };
}

async function settle(
  fixture: ReturnType<typeof setup>['fixture'],
): Promise<HTMLElement> {
  await fixture.whenStable();
  await new Promise((resolve) => setTimeout(resolve));
  await fixture.whenStable();
  return fixture.nativeElement;
}

describe('GuestPage', () => {
  it('shows the event with the organizer, name field and limits', async () => {
    const { fixture } = setup(async () => event);
    const el = await settle(fixture);
    expect(el.querySelector('h1')?.textContent).toContain('Wesele Ani i Tomka');
    expect(el.textContent).toContain('Zbiórkę prowadzą: Ania i Tomek');
    expect(el.textContent).toContain('Twoje imię');
    expect(el.textContent).toContain('Do 50 plików z tego urządzenia');
  });

  it('asks for the PIN first when the event is protected', async () => {
    const { fixture } = setup(async () => ({ ...event, requiresPin: true }));
    const el = await settle(fixture);
    expect(el.textContent).toContain('Podaj PIN zbiórki');
    expect(el.querySelectorAll('input[inputmode="numeric"]')).toHaveLength(1);
  });

  it.each([
    [404, 'EVENT_NOT_FOUND', 'Nie ma takiej zbiórki'],
    [410, 'EVENT_CLOSED', 'Zbiórka zamknięta'],
    [503, 'STORAGE_UNAVAILABLE', 'Zbiórka chwilowo niedostępna'],
  ])('shows the %s state', async (status, code, title) => {
    const { fixture } = setup(async () => {
      throw new HttpErrorResponse({
        status,
        error: { code, reason: code, eventName: 'Wesele' },
      });
    });
    const el = await settle(fixture);
    expect(el.querySelector('h1')?.textContent).toContain(title);
    if (status !== 404) expect(el.textContent).toContain('Wesele');
  });

  it('skips a file over the limit before sending, with the reason', async () => {
    const { api, fixture } = setup(async () => event);
    const el = await settle(fixture);
    const input = el.querySelector<HTMLInputElement>(
      'input[type="file"][multiple]',
    );
    expect(input).not.toBeNull();
    const big = new File([new Uint8Array(2000)], 'duze.jpg', {
      type: 'image/jpeg',
    });
    Object.defineProperty(input, 'files', { value: [big] });
    input?.dispatchEvent(new Event('change'));
    await settle(fixture);
    expect(el.textContent).toContain('duze.jpg – limit to');
    expect(api.start).not.toHaveBeenCalled();
  });

  it('accepts a HEIC photo the phone picker gave without a type', async () => {
    const { api, fixture } = setup(async () => event);
    api.start.mockReturnValue(new Promise(() => undefined));
    const el = await settle(fixture);
    const input = el.querySelector<HTMLInputElement>(
      'input[type="file"][multiple]',
    );
    const heic = new File([new Uint8Array(10)], 'IMG_0001.HEIC', { type: '' });
    Object.defineProperty(input, 'files', { value: [heic] });
    input?.dispatchEvent(new Event('change'));
    await settle(fixture);
    expect(el.textContent).not.toContain('tego typu plików');
    expect(api.start).toHaveBeenCalledWith(
      'ABC123',
      expect.objectContaining({
        fileName: 'IMG_0001.HEIC',
        mimeType: 'image/heic',
      }),
    );
  });

  function pick(el: HTMLElement, name = 'IMG_0001.jpg'): void {
    const input = el.querySelector<HTMLInputElement>(
      'input[type="file"][multiple]',
    );
    const file = new File([new Uint8Array(100)], name, { type: 'image/jpeg' });
    Object.defineProperty(input, 'files', { value: [file] });
    input?.dispatchEvent(new Event('change'));
  }

  function button(el: HTMLElement, name: string): HTMLButtonElement {
    const found = [...el.querySelectorAll('button')].find((b) =>
      b.textContent?.includes(name),
    );
    if (!found) throw new Error(`no button ${name}`);
    return found;
  }

  describe('header and idle scene', () => {
    it('shows the upload-only tag, the title and the folder note', async () => {
      const { fixture } = setup(async () => event);
      const el = await settle(fixture);
      expect(el.querySelector('main header')?.textContent).toContain(
        'Tylko dodawanie',
      );
      expect(el.querySelector('h1')?.textContent).toContain(
        'Wesele Ani i Tomka',
      );
      expect(el.textContent).toContain('Pliki trafią do folderu organizatora.');
    });

    it('offers the drop zone, the picker button and the limits', async () => {
      const { fixture } = setup(async () => event);
      const el = await settle(fixture);
      expect(el.querySelector('h2')?.textContent).toContain('Dodaj zdjęcia');
      expect(el.textContent).toContain('Wybierz pliki');
      expect(el.textContent).toContain('Limity: maks.');
      expect(el.textContent).toContain('JPG, PNG');
      expect(el.querySelector('input[capture]')).toBeNull();
    });
  });

  describe('PIN scene', () => {
    const pinEvent = { ...event, requiresPin: true };

    it('shows a wrong PIN under the cells and links it to the field', async () => {
      const { api, fixture } = setup(async () => pinEvent);
      api.pin.mockRejectedValue(
        new HttpErrorResponse({
          status: 401,
          error: { code: 'INVALID_PIN', reason: 'INVALID_PIN' },
        }),
      );
      const el = await settle(fixture);
      const input = el.querySelector<HTMLInputElement>('input[inputmode]');
      if (!input) throw new Error('no PIN input');
      input.value = '111111';
      input.dispatchEvent(new Event('input'));
      el.querySelector('form')?.dispatchEvent(
        new Event('submit', { cancelable: true }),
      );
      await settle(fixture);
      const alert = el.querySelector('[role="alert"]');
      expect(alert?.textContent).toContain('Ten PIN jest nieprawidłowy.');
      expect(input.getAttribute('aria-describedby')).toBe(alert?.id);
      expect(input.selectionEnd).toBe(6);
    });

    it('reads Retry-After of a 429 in seconds, then in minutes', async () => {
      const { api, fixture } = setup(async () => pinEvent);
      const locked = (seconds: number) =>
        new HttpErrorResponse({
          status: 429,
          headers: new HttpHeaders({ 'Retry-After': String(seconds) }),
        });
      api.pin
        .mockRejectedValueOnce(locked(30))
        .mockRejectedValueOnce(locked(600));
      const el = await settle(fixture);
      const input = el.querySelector<HTMLInputElement>('input[inputmode]');
      const form = el.querySelector('form');
      if (!input || !form) throw new Error('no PIN form');
      input.value = '1234';
      input.dispatchEvent(new Event('input'));
      form.dispatchEvent(new Event('submit', { cancelable: true }));
      await settle(fixture);
      expect(el.querySelector('[role="alert"]')?.textContent).toContain(
        'za 30 s',
      );
      form.dispatchEvent(new Event('submit', { cancelable: true }));
      await settle(fixture);
      expect(el.querySelector('[role="alert"]')?.textContent).toContain(
        'za 10 min',
      );
    });
  });

  describe('queue scenes', () => {
    it('counts sent files in a status and shows the file name as text only', async () => {
      const { api, fixture } = setup(async () => event);
      api.start.mockReturnValue(new Promise(() => undefined));
      const el = await settle(fixture);
      pick(el, '<b>x</b>.jpg');
      await settle(fixture);
      expect(el.querySelector('h2')?.textContent).toContain('Wysyłanie zdjęć');
      expect(el.querySelector('[role="status"]')?.textContent).toContain(
        '0 / 1 plików wysłanych',
      );
      expect(el.textContent).toContain('<b>x</b>.jpg');
      expect(el.querySelector('li b')).toBeNull();
      expect(el.textContent).toContain('Wysyłanie · 0%');
      expect(el.textContent).toContain(
        'Zostaw tę stronę otwartą do zakończenia wysyłania.',
      );
      expect(el.querySelectorAll('progress')).toHaveLength(2);
      expect(el.querySelector('img')).toBeNull();
    });

    it('pauses with a status when the network is gone', async () => {
      const { api, fixture } = setup(async () => event);
      api.start.mockReturnValue(new Promise(() => undefined));
      const el = await settle(fixture);
      pick(el);
      await settle(fixture);
      globalThis.dispatchEvent(new Event('offline'));
      await settle(fixture);
      expect(el.querySelector('h2')?.textContent).toContain(
        'Wysyłanie wstrzymane',
      );
      const notice = [...el.querySelectorAll('[role="status"]')].find((n) =>
        n.textContent?.includes('Brak internetu.'),
      );
      expect(notice).toBeDefined();
      expect(el.textContent).toContain('Wstrzymane · 0%');
      globalThis.dispatchEvent(new Event('online'));
    });

    it('announces a failed file and retries it', async () => {
      const { api, fixture } = setup(async () => event);
      api.start.mockRejectedValueOnce(
        new HttpErrorResponse({ status: 400, error: {} }),
      );
      api.start.mockReturnValue(new Promise(() => undefined));
      const el = await settle(fixture);
      pick(el);
      await settle(fixture);
      expect(el.querySelector('h2')?.textContent).toContain(
        'Jeden plik wymaga ponowienia',
      );
      expect(el.querySelector('[role="alert"]')).not.toBeNull();
      button(el, 'Ponów plik').click();
      await settle(fixture);
      expect(api.start).toHaveBeenCalledTimes(2);
      expect(el.querySelector('h2')?.textContent).toContain('Wysyłanie zdjęć');
    });

    it('ends with the done scene and goes back to adding files', async () => {
      const { api, fixture } = setup(async () => event);
      api.start.mockResolvedValue({
        uploadId: 'u1',
        mode: 'proxy',
        chunkSize: 1000,
      });
      api.chunk.mockResolvedValue(100);
      api.complete.mockResolvedValue({ uploadedCount: 1, remaining: 49 });
      const el = await settle(fixture);
      pick(el);
      await settle(fixture);
      expect(el.querySelector('h2')?.textContent).toContain(
        'Zdjęcia zostały wysłane',
      );
      expect(el.querySelector('[role="status"]')?.textContent).toContain(
        '1 / 1 plików wysłanych',
      );
      expect(el.textContent).not.toContain('Zostaw tę stronę otwartą');
      button(el, 'Dodaj kolejne pliki').click();
      await settle(fixture);
      expect(el.querySelector('h2')?.textContent).toContain('Dodaj zdjęcia');
    });
  });
});
