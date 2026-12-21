import { HttpErrorResponse } from '@angular/common/http';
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
    expect(el.textContent).toContain('Podaj kod PIN');
    expect(el.querySelectorAll('input[inputmode="numeric"]')).toHaveLength(4);
  });

  it.each([
    [404, 'EVENT_NOT_FOUND', 'Nie ma takiej zbiórki'],
    [410, 'EVENT_CLOSED', 'Zbiórka zakończona'],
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
});
