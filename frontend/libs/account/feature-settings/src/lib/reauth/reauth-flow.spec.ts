import { LiveAnnouncer } from '@angular/cdk/a11y';
import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { AccountApi } from '@fr-tech/account/data-access';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import settingsPl from '../../i18n/pl.json';
import { needsConfirmation, ReauthFlow } from './reauth-flow';

const status = {
  confirmed: false,
  expired: false,
  twoFactor: false,
  firstStepDone: false,
  hasPassword: true,
  googleLinked: true,
  hasRecoveryCodes: true,
};

function problem(
  httpStatus: number,
  body: unknown,
  headers: Record<string, string> = {},
) {
  return new HttpErrorResponse({
    status: httpStatus,
    error: body,
    headers: new HttpHeaders(headers),
  });
}

describe('ReauthFlow', () => {
  const api = {
    reauthStatus: vi.fn(),
    reauthPassword: vi.fn(),
    requestReauthCode: vi.fn(),
    reauthEmailCode: vi.fn(),
    reauthTwoFactor: vi.fn(),
  };
  const announcer = { announce: vi.fn(async () => undefined) };

  function create(): ReauthFlow {
    TestBed.configureTestingModule({
      providers: [
        ReauthFlow,
        { provide: AccountApi, useValue: api },
        { provide: LiveAnnouncer, useValue: announcer },
        provideI18nTesting({ settings: settingsPl }),
      ],
    });
    return TestBed.inject(ReauthFlow);
  }

  beforeEach(() => {
    vi.clearAllMocks();
    api.reauthStatus.mockResolvedValue(status);
  });

  it('passes at once when a confirmation of the last 10 minutes exists', async () => {
    api.reauthStatus.mockResolvedValue({ ...status, confirmed: true });
    const flow = create();
    expect(await flow.require('email')).toBe(true);
    expect(flow.context()).toBeNull();
  });

  it('opens on the password screen and closes confirmed after the password (c1)', async () => {
    const flow = create();
    const result = flow.require('del');
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    expect(flow.context()).toBe('del');
    api.reauthPassword.mockResolvedValue({
      confirmed: true,
      secondStepRequired: false,
    });
    await flow.submitPassword('Secret123');
    expect(await result).toBe(true);
    expect(announcer.announce).toHaveBeenCalledWith(
      expect.stringContaining('Potwierdzone.'),
      'polite',
    );
    expect(flow.context()).toBeNull();
  });

  it('starts on the methods screen without a password (c2)', async () => {
    api.reauthStatus.mockResolvedValue({ ...status, hasPassword: false });
    const flow = create();
    void flow.require('email');
    await vi.waitFor(() => expect(flow.view()).toBe('methods'));
  });

  it('asks for the app code after the first step on a 2FA account (c4)', async () => {
    const flow = create();
    const result = flow.require('email');
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    api.reauthPassword.mockResolvedValue({
      confirmed: false,
      secondStepRequired: true,
    });
    await flow.submitPassword('Secret123');
    expect(flow.view()).toBe('appCode');
    api.reauthTwoFactor.mockResolvedValue({
      confirmed: true,
      secondStepRequired: false,
    });
    await flow.submitApp('123456');
    expect(api.reauthTwoFactor).toHaveBeenCalledWith({ code: '123456' });
    expect(await result).toBe(true);
  });

  it('resumes at the second step after Google (second)', async () => {
    api.reauthStatus.mockResolvedValue({
      ...status,
      twoFactor: true,
      firstStepDone: true,
    });
    const flow = create();
    void flow.require('email', 'second');
    await vi.waitFor(() => expect(flow.view()).toBe('appCode'));
  });

  it('shows the wrong password with the attempts left (c6)', async () => {
    const flow = create();
    void flow.require('email');
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    api.reauthPassword.mockRejectedValue(
      problem(401, { code: 'INVALID_PASSWORD', attemptsLeft: 2 }),
    );
    await flow.submitPassword('bad');
    expect(flow.problem()).toBe('password');
    expect(flow.attemptsLeft()).toBe(2);
  });

  it('locks with a countdown on 429 (c8)', async () => {
    const flow = create();
    void flow.require('email');
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    api.reauthPassword.mockRejectedValue(
      problem(429, { code: 'TOO_MANY_REQUESTS' }, { 'Retry-After': '120' }),
    );
    await flow.submitPassword('bad');
    expect(flow.view()).toBe('locked');
    expect(flow.lockLeft()).toBe(120);
    flow.unlock();
    expect(flow.view()).toBe('password');
  });

  it('reports a lost connection without leaving the screen (c1n)', async () => {
    const flow = create();
    void flow.require('email');
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    api.reauthPassword.mockRejectedValue(problem(0, null));
    await flow.submitPassword('Secret123');
    expect(flow.problem()).toBe('network');
    expect(flow.view()).toBe('password');
  });

  it('asks for the e-mail code and counts down before another (c3)', async () => {
    const flow = create();
    void flow.require('email');
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    api.requestReauthCode.mockResolvedValue(60);
    await flow.sendEmailCode();
    expect(flow.view()).toBe('emailCode');
    expect(flow.resendLeft()).toBe(60);
  });

  it('starts the Google round-trip with the context (c10)', async () => {
    const flow = create();
    void flow.require('del');
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    const navigate = vi.fn();
    flow.startGoogle(navigate);
    expect(navigate).toHaveBeenCalledWith(
      '/Identity/Google/Start?reauth=true&ctx=del',
    );
  });

  it('repeats the operation once after the confirmation expired (c13)', async () => {
    const flow = create();
    const operation = vi
      .fn<() => Promise<string>>()
      .mockRejectedValueOnce(problem(403, { code: 'REAUTH_EXPIRED' }))
      .mockResolvedValueOnce('done');
    const result = flow.withConfirmation('email', operation);
    await vi.waitFor(() => expect(flow.view()).toBe('password'));
    expect(flow.expired()).toBe(true);
    api.reauthPassword.mockResolvedValue({
      confirmed: true,
      secondStepRequired: false,
    });
    await flow.submitPassword('Secret123');
    expect(await result).toBe('done');
    expect(operation).toHaveBeenCalledTimes(2);
  });

  it('rethrows when the window is closed', async () => {
    const flow = create();
    const failure = problem(403, { code: 'REAUTH_REQUIRED' });
    const result = flow.withConfirmation('email', () =>
      Promise.reject(failure),
    );
    await vi.waitFor(() => expect(flow.context()).toBe('email'));
    flow.cancel();
    await expect(result).rejects.toBe(failure);
  });

  it('recognises only the 403 confirmation codes', () => {
    expect(needsConfirmation(problem(403, { code: 'REAUTH_REQUIRED' }))).toBe(
      'REAUTH_REQUIRED',
    );
    expect(needsConfirmation(problem(400, { code: 'REAUTH_REQUIRED' }))).toBe(
      null,
    );
    expect(needsConfirmation(problem(403, { code: 'OTHER' }))).toBeNull();
  });
});
