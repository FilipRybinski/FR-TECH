import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type {
  AccountDto,
  IdentityDto,
} from '@myapp/shared/util-api-contracts/identity/types';
import { API_BASE_URL } from '@myapp/shared/util-config';

import { AccountApi } from './account-api';
import { hasControlCharacters } from './account-rules';
import { fieldErrorCodes } from './field-errors';

// Typed with the generated contract: a backend change shows up here at compile time.
const account: AccountDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'anna@example.com',
  name: 'Anna',
  surname: 'Nowak',
  createdAt: '2026-11-12T10:00:00Z',
  emailConfirmedAt: null,
  hasPassword: true,
  pendingEmail: null,
  twoFactorEnabled: false,
  recoveryCodesLeft: 0,
  google: { linked: true, email: null },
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

  it('saves the profile and returns the user', async () => {
    const { api, backend } = setup();
    const result = api.updateProfile({ name: 'Ola', surname: 'Nowak' });
    const req = backend.expectOne('/Identity/UpdateProfile');
    expect(req.request.body).toEqual({ name: 'Ola', surname: 'Nowak' });
    req.flush({
      id: account.id,
      email: account.email,
      name: 'Ola',
      surname: 'Nowak',
      preferences: {
        theme: 'light',
        language: 'pl',
        emailNotifications: false,
        textScale: 'md',
      },
      role: 'User',
      deniedModules: [],
      googleLinked: true,
      hasPassword: true,
      twoFactorEnabled: false,
    } satisfies IdentityDto);
    expect((await result).name).toBe('Ola');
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
          name: [{ code: 'NotEmpty', message: 'x' }],
          surname: [{ code: 'INVALID_CHARACTERS', message: 'y' }],
        },
      },
    });
    expect(fieldErrorCodes(error)).toEqual({
      name: 'NotEmpty',
      surname: 'INVALID_CHARACTERS',
    });
  });

  it('is empty for other errors', () => {
    expect(fieldErrorCodes(new HttpErrorResponse({ status: 500 }))).toEqual({});
    expect(fieldErrorCodes(new Error('x'))).toEqual({});
  });
});

describe('hasControlCharacters', () => {
  it('finds tabs and new lines, not accents or dashes', () => {
    expect(hasControlCharacters(`Ann${String.fromCharCode(9)}a`)).toBe(true);
    expect(hasControlCharacters(`Now${String.fromCharCode(10)}ak`)).toBe(true);
    expect(hasControlCharacters("Zoë O'Brien-Łęcka")).toBe(false);
  });
});
