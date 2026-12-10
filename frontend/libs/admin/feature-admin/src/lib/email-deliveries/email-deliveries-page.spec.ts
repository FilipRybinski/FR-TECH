import { TestBed } from '@angular/core/testing';

import { adminProviders, fakeApi, settle } from '../testing';
import { EmailDeliveriesPage } from './email-deliveries-page';

describe('EmailDeliveriesPage', () => {
  it('keeps the table in place when loading resolves to an empty list', async () => {
    const api = fakeApi();
    let resolve: (events: never[]) => void = () => undefined;
    api.emailDeliveries.mockReturnValue(
      new Promise((done) => (resolve = done)),
    );
    TestBed.configureTestingModule({ providers: adminProviders(api) });
    const fixture = TestBed.createComponent(EmailDeliveriesPage);
    fixture.detectChanges();

    const page: HTMLElement = fixture.nativeElement;
    const table = page.querySelector('table');
    expect(table?.querySelector('thead')).toBeTruthy();
    expect(table?.querySelector('[role="status"]')).toBeTruthy();

    resolve([]);
    await settle(fixture);

    expect(page.querySelector('table')).toBe(table);
    expect(table?.querySelector('[role="status"]')).toBeNull();
    expect(table?.querySelector('tbody')?.textContent?.trim()).toBeTruthy();
  });

  it('displays masked recipients and delivery outcomes', async () => {
    const api = fakeApi();
    api.emailDeliveries.mockResolvedValue([
      {
        id: 'delivery-1',
        recipient: 'a***@example.com',
        status: 'delivered',
        occurredAt: '2026-12-09T12:00:00Z',
      },
      {
        id: 'delivery-2',
        recipient: 'b***@example.com',
        status: 'permanent_fail',
        occurredAt: '2026-12-09T11:00:00Z',
      },
    ]);
    TestBed.configureTestingModule({ providers: adminProviders(api) });
    const fixture = TestBed.createComponent(EmailDeliveriesPage);
    await settle(fixture);

    const page: HTMLElement = fixture.nativeElement;
    expect(page.textContent).toContain('a***@example.com');
    expect(page.textContent).toContain('Dostarczono');
    expect(page.textContent).toContain('Trwały błąd');
  });
});
