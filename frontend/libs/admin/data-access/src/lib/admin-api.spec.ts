import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@myapp/shared/util-config';

import { AdminApi } from './admin-api';

const U1 = '7d1f6c1e-0000-4000-8000-000000000001';
const U2 = '7d1f6c1e-0000-4000-8000-000000000002';

const user = {
  id: U1,
  email: 'anna@example.com',
  name: 'Anna',
  surname: 'Nowak',
  initials: 'AN',
  role: 'User',
  status: 'active',
  deniedModules: [],
  createdAt: '2026-12-06T10:00:00Z',
  lastSeenAt: null,
  deletedAt: null,
  purgeAt: null,
  deletedBySelf: false,
  twoFactorEnabled: false,
};

function setup() {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: API_BASE_URL, useValue: '' },
    ],
  });
  return {
    api: TestBed.inject(AdminApi),
    backend: TestBed.inject(HttpTestingController),
  };
}

describe('AdminApi', () => {
  it('reads and parses Mailgun delivery events', async () => {
    const { api, backend } = setup();
    const result = api.emailDeliveries();
    const event = {
      id: U1,
      recipient: 'a***@example.com',
      status: 'delivered',
      occurredAt: '2026-12-09T12:00:00Z',
    };

    const request = backend.expectOne('/Mailer/admin/deliveries');
    expect(request.request.method).toBe('GET');
    request.flush([event]);

    expect(await result).toEqual([event]);
  });

  it('sends only the filters that are set and parses the page', async () => {
    const { api, backend } = setup();
    const page = api.listUsers(
      { query: ' anna ', status: 'pending', role: null },
      null,
    );

    const req = backend.expectOne((r) => r.url === '/Identity/admin/users');
    expect(req.request.params.keys().sort()).toEqual([
      'limit',
      'query',
      'status',
    ]);
    expect(req.request.params.get('query')).toBe('anna');
    req.flush({
      items: [user],
      nextCursor: 'c2',
      total: 1,
      counts: {
        all: 1,
        active: 1,
        pending: 0,
        blocked: 0,
        deleted: 0,
        deactivated: 0,
      },
    });

    expect((await page).items[0]?.email).toBe('anna@example.com');
  });

  it('sends a bulk action with its block options', async () => {
    const { api, backend } = setup();
    const result = api.bulk('block', [U1, U2], {
      until: null,
      reason: 'Spam',
      showReason: true,
    });

    const req = backend.expectOne('/Identity/admin/users/bulk');
    expect(req.request.body).toEqual({
      action: 'block',
      ids: [U1, U2],
      block: { until: null, reason: 'Spam', showReason: true },
    });
    req.flush({
      succeeded: [U1],
      failed: [{ id: U2, code: 'CANNOT_MODIFY_YOURSELF', reason: 'x' }],
    });

    expect((await result).failed[0]?.code).toBe('CANNOT_MODIFY_YOURSELF');
  });

  it('withdraws an announcement and sends a batch to chosen users', async () => {
    const { api, backend } = setup();
    const withdrawn = api.withdraw('n1');
    backend
      .expectOne({ method: 'DELETE', url: '/Notification/announcements/n1' })
      .flush(null, { status: 204, statusText: 'No Content' });
    await withdrawn;

    const sent = api.sendDirectBatch({
      recipientIds: [U1],
      title: 'T',
      text: 'X',
      link: null,
      sendEmail: true,
    });
    backend.expectOne('/Notification/direct/batch').flush({
      batchId: '7d1f6c1e-0000-4000-8000-0000000000b1',
      sent: [U1],
      failed: [],
    });
    expect((await sent).batchId).toBe('7d1f6c1e-0000-4000-8000-0000000000b1');
  });
});
