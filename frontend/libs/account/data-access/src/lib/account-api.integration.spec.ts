import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@fr-tech/shared/util-config';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';

import { AccountApi } from './account-api';

const origin = 'http://identity.test';
const server = setupServer();

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

describe('AccountApi using HTTP', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        { provide: API_BASE_URL, useValue: origin },
      ],
    });
  });

  it('sends the delete confirmation and reads the deletion date', async () => {
    server.use(
      http.post(origin + '/Identity/DeleteAccount', async ({ request }) => {
        expect(await request.json()).toEqual({ confirmation: 'USUŃ' });
        return HttpResponse.json({
          action: 'delete',
          deletionAt: '2027-01-07T10:00:00Z',
        });
      }),
    );

    await expect(
      TestBed.inject(AccountApi).deleteAccount('USUŃ'),
    ).resolves.toEqual({
      kind: 'done',
      deletionAt: '2027-01-07T10:00:00Z',
    });
  });

  it('rejects an invalid payload returned by the account endpoint', async () => {
    server.use(
      http.get(origin + '/Identity/Account', () =>
        HttpResponse.json({ id: 12 }),
      ),
    );

    await expect(TestBed.inject(AccountApi).account()).rejects.toThrow();
  });
});
