import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@myapp/shared/util-config';

import { AdminApi } from './admin-api';

const user = {
  id: 'u1',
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
      counts: { all: 1, active: 1, pending: 0, blocked: 0, deleted: 0 },
    });

    expect((await page).items[0]?.email).toBe('anna@example.com');
  });

  it('sends a bulk action with its block options', async () => {
    const { api, backend } = setup();
    const result = api.bulk('block', ['u1', 'u2'], {
      until: null,
      reason: 'Spam',
      showReason: true,
    });

    const req = backend.expectOne('/Identity/admin/users/bulk');
    expect(req.request.body).toEqual({
      action: 'block',
      ids: ['u1', 'u2'],
      block: { until: null, reason: 'Spam', showReason: true },
    });
    req.flush({
      succeeded: ['u1'],
      failed: [{ id: 'u2', code: 'CANNOT_MODIFY_YOURSELF', reason: 'x' }],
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
      recipientIds: ['u1'],
      title: 'T',
      text: 'X',
      link: null,
      sendEmail: true,
    });
    backend
      .expectOne('/Notification/direct/batch')
      .flush({ batchId: 'b1', sent: ['u1'], failed: [] });
    expect((await sent).batchId).toBe('b1');
  });
});
