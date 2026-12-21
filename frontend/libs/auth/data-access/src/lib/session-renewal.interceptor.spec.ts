import {
  HttpClient,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { API_BASE_URL } from '@fr-tech/shared/util-config';
import { firstValueFrom } from 'rxjs';

import { AuthStore } from './auth-store';
import { sessionRenewalInterceptor } from './session-renewal.interceptor';

function setup(renewed: { id: string } | null) {
  const store = {
    isAuthenticated: () => true,
    refreshSession: vi.fn(async () => renewed),
  };
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([sessionRenewalInterceptor])),
      provideHttpClientTesting(),
      { provide: API_BASE_URL, useValue: '' },
      { provide: AuthStore, useValue: store },
    ],
  });
  return {
    store,
    http: TestBed.inject(HttpClient),
    backend: TestBed.inject(HttpTestingController),
  };
}

const flush = () => new Promise((resolve) => setTimeout(resolve));

describe('sessionRenewalInterceptor', () => {
  it('renews a stale token once and repeats the request', async () => {
    const { store, http, backend } = setup({ id: 'u1' });
    const result = firstValueFrom(http.get('/Notification/unread-count'));

    backend
      .expectOne('/Notification/unread-count')
      .flush(null, { status: 401, statusText: 'Unauthorized' });
    await flush();
    backend.expectOne('/Notification/unread-count').flush({ count: 2 });

    expect(await result).toEqual({ count: 2 });
    expect(store.refreshSession).toHaveBeenCalledOnce();
  });

  it('goes to the login page when the session is gone', async () => {
    const { http, backend } = setup(null);
    const navigate = vi
      .spyOn(TestBed.inject(Router), 'navigateByUrl')
      .mockResolvedValue(true);
    const result = firstValueFrom(http.get('/Notification/unread-count'));

    backend
      .expectOne('/Notification/unread-count')
      .flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(result).rejects.toMatchObject({ status: 401 });
    expect(navigate).toHaveBeenCalledWith('/login');
  });

  it('leaves the session requests alone', async () => {
    const { store, http, backend } = setup({ id: 'u1' });
    const result = firstValueFrom(http.post('/Identity/SignIn', {}));

    backend
      .expectOne('/Identity/SignIn')
      .flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(result).rejects.toMatchObject({ status: 401 });
    expect(store.refreshSession).not.toHaveBeenCalled();
  });
});
