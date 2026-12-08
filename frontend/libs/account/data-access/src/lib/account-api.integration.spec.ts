import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@myapp/shared/util-config';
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

  it('sends the delete confirmation and interprets an accepted email flow', async () => {
    server.use(
      http.post(origin + '/Identity/DeleteAccount', async ({ request }) => {
        expect(await request.json()).toEqual({
          password: null,
          confirmation: 'USUŃ',
        });
        return new HttpResponse(null, { status: 202 });
      }),
    );

    await expect(
      TestBed.inject(AccountApi).deleteAccount(null, 'USUŃ'),
    ).resolves.toEqual({
      kind: 'emailed',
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
