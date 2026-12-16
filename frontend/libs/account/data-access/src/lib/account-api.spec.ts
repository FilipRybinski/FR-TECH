import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { AccountDto } from '@myapp/shared/util-api-contracts/identity/types';
import { API_BASE_URL } from '@myapp/shared/util-config';

import { AccountApi } from './account-api';
import { fieldErrorCodes } from './field-errors';

// Typed with the generated contract: a backend change shows up here at compile time.
const account: AccountDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'anna@example.com',
  createdAt: '2026-11-12T10:00:00Z',
  emailConfirmedAt: null,
  hasPassword: true,
  pendingEmail: null,
  twoFactorEnabled: false,
  recoveryCodesLeft: 0,
  google: { linked: true, email: null },
  twoFactorDisable: null,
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
    api: TestBed.inject(AccountApi),
    backend: TestBed.inject(HttpTestingController),
  };
}

describe('AccountApi', () => {
  it('reads the account settings', async () => {
    const { api, backend } = setup();
    const result = api.account();
    backend.expectOne('/Identity/Account').flush(account);
    expect(await result).toEqual(account);
  });
});

describe('AccountApi security and account actions', () => {
  it('posts the current and new passwords', async () => {
    const { api, backend } = setup();
    const body = {
      currentPassword: 'old-password1',
      newPassword: 'new-password2',
    };
    const result = api.changePassword(body);
    const request = backend.expectOne({
      method: 'POST',
      url: '/Identity/ChangePassword',
    });
    expect(request.request.body).toEqual(body);
    request.flush(null, { status: 204, statusText: 'No Content' });
    await result;
  });

  it('parses the QR setup and recovery codes', async () => {
    const { api, backend } = setup();
    const setupResult = api.setupTwoFactor('password1');
    const setupPayload = {
      secret: 'example',
      otpauthUri: 'otpauth://totp/test',
    };
    backend.expectOne('/Identity/TwoFactor/Setup').flush(setupPayload);
    expect(await setupResult).toEqual(setupPayload);

    const codes = api.enableTwoFactor('123456');
    const request = backend.expectOne('/Identity/TwoFactor/Enable');
    expect(request.request.body).toEqual({ code: '123456' });
    request.flush({ recoveryCodes: ['ABCD-EFGH'] });
    expect(await codes).toEqual(['ABCD-EFGH']);
  });

  it('asks for new recovery codes with the password and a code', async () => {
    const { api, backend } = setup();
    const codes = api.newRecoveryCodes('password1', '123456');
    const request = backend.expectOne('/Identity/TwoFactor/RecoveryCodes');
    expect(request.request.body).toEqual({
      password: 'password1',
      code: '123456',
    });
    request.flush({ recoveryCodes: ['ABCD-EFGH'] });
    expect(await codes).toEqual(['ABCD-EFGH']);
  });

  it('distinguishes mail confirmation, deactivation and deletion', async () => {
    const { api, backend } = setup();
    const emailed = api.deleteAccount(null, 'DELETE');
    const emailRequest = backend.expectOne('/Identity/DeleteAccount');
    expect(emailRequest.request.body).toEqual({
      password: null,
      confirmation: 'DELETE',
    });
    emailRequest.flush(null, { status: 202, statusText: 'Accepted' });
    expect(await emailed).toEqual({ kind: 'emailed' });

    const deactivated = api.deactivateAccount('password1');
    backend
      .expectOne('/Identity/DeactivateAccount')
      .flush(null, { status: 204, statusText: 'No Content' });
    expect(await deactivated).toEqual({ kind: 'done', deletionAt: null });

    const deleted = api.deleteAccount('password1', 'DELETE');
    const deletionAt = '2027-01-07T10:00:00Z';
    backend
      .expectOne('/Identity/DeleteAccount')
      .flush({ action: 'delete', deletionAt });
    expect(await deleted).toEqual({ kind: 'done', deletionAt });
  });
});

describe('fieldErrorCodes', () => {
  it('takes the first code of each field from VALIDATION_FAILED', () => {
    const error = new HttpErrorResponse({
      status: 400,
      error: {
        code: 'VALIDATION_FAILED',
        errors: {
          email: [{ code: 'NotEmpty', message: 'x' }],
          password: [{ code: 'INVALID_CHARACTERS', message: 'y' }],
        },
      },
    });
    expect(fieldErrorCodes(error)).toEqual({
      email: 'NotEmpty',
      password: 'INVALID_CHARACTERS',
    });
  });

  it('is empty for other errors', () => {
    expect(fieldErrorCodes(new HttpErrorResponse({ status: 500 }))).toEqual({});
    expect(fieldErrorCodes(new Error('x'))).toEqual({});
  });
});

describe('AccountApi delayed switch-off and trusted browsers', () => {
  const pending = {
    id: '7d1f6c1e-0000-4000-8000-0000000000a1',
    mode: 'trusted',
    requestedAt: '2026-12-16T10:00:00Z',
    deadlineAt: '2026-12-19T10:00:00Z',
  };

  it('reads the waiting request and null when none waits', async () => {
    const { api, backend } = setup();
    const waiting = api.twoFactorDisable();
    backend.expectOne('/Identity/TwoFactor/DisableRequest').flush({ pending });
    expect(await waiting).toEqual(pending);
    const none = api.twoFactorDisable();
    backend
      .expectOne('/Identity/TwoFactor/DisableRequest')
      .flush({ pending: null });
    expect(await none).toBeNull();
  });

  it('cancels the waiting request with DELETE', async () => {
    const { api, backend } = setup();
    const result = api.cancelTwoFactorDisable();
    backend
      .expectOne({
        method: 'DELETE',
        url: '/Identity/TwoFactor/DisableRequest',
      })
      .flush(null, { status: 204, statusText: 'No Content' });
    await result;
  });

  it('lists, removes one and removes all trusted browsers', async () => {
    const { api, backend } = setup();
    const list = api.trustedBrowsers();
    backend.expectOne('/Identity/TwoFactor/TrustedBrowsers').flush([]);
    expect(await list).toEqual([]);
    const one = api.removeTrustedBrowser('b 1');
    backend
      .expectOne({
        method: 'DELETE',
        url: '/Identity/TwoFactor/TrustedBrowsers/b%201',
      })
      .flush(null, { status: 204, statusText: 'No Content' });
    await one;
    const all = api.removeAllTrustedBrowsers();
    backend
      .expectOne({
        method: 'POST',
        url: '/Identity/TwoFactor/TrustedBrowsers/RemoveAll',
      })
      .flush(null, { status: 204, statusText: 'No Content' });
    await all;
  });
});
