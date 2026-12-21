import { computed, inject } from '@angular/core';
import {
  patchState,
  signalStore,
  withComputed,
  withMethods,
  withProps,
  withState,
} from '@ngrx/signals';
import { injectDispatch } from '@ngrx/signals/events';
import { featureFlagsQueryKey } from '@fr-tech/shared/data-access-feature-flags';
import { PreferencesStore } from '@fr-tech/shared/state';
import type {
  AccountActionDto,
  CompleteSignUp,
  IdentityDto,
  ResetPassword,
  SignIn,
  SignInTwoFactor,
  SignInWithEmailCode,
  SignUp,
  StartTwoFactorDisable,
  ResetPasswordCheckDto,
  TwoFactorDisableCheckDto,
  TwoFactorDisableStatusDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';
import { injectQuery, QueryClient } from '@tanstack/angular-query';

import { AuthApi } from './auth-api';
import { authEvents } from './auth-events';
import { authQueryKeys, sessionQueryOptions } from './auth-queries';
import type { AuthStatus, SignInResult } from './models';
import { writeRememberedLoginEmail } from './remembered-login';

/**
 * Who is signed in (NgRx SignalStore). The session itself is the HttpOnly
 * cookie; the user comes from the cached IsAuthorized query (TanStack Query),
 * so it is asked for once, not on every navigation. login/logout update that
 * cache and dispatch global authEvents. Errors of login/register are rethrown
 * as HttpErrorResponse: map them with toAuthError().
 */
export const AuthStore = signalStore(
  { providedIn: 'root' },
  /** `renewals`: bumped on every refresh-token renewal (the hub reconnects with the new cookie). */
  withState({ renewals: 0 }),
  withProps(() => {
    const api = inject(AuthApi);
    return {
      _api: api,
      _queryClient: inject(QueryClient),
      _dispatch: injectDispatch(authEvents),
      _preferences: inject(PreferencesStore),
      _session: injectQuery(() => sessionQueryOptions(api)),
    };
  }),
  withComputed(({ _session }) => {
    const user = computed<IdentityDto | null>(() => _session.data() ?? null);
    return {
      user,
      status: computed<AuthStatus>(() => {
        if (_session.isPending()) {
          return 'unknown';
        }
        return user() ? 'authenticated' : 'anonymous';
      }),
      isAuthenticated: computed(() => user() !== null),
      /** Role Administrator (the admin panel also needs the `management` flag: adminGuard). */
      isAdmin: computed(() => user()?.role === 'Administrator'),
      /** Modules the administrator took away from this user. */
      deniedModules: computed<readonly string[]>(
        () => user()?.deniedModules ?? [],
      ),
    };
  }),
  withMethods((store) => {
    const { _api, _queryClient, _dispatch, _preferences } = store;
    const setSession = (identity: IdentityDto | null) =>
      _queryClient.setQueryData(authQueryKeys.session(), identity);
    /** A finished sign-in starts the session; a step leaves it as it is. */
    const signedIn = (result: SignInResult): SignInResult => {
      if (result.kind === 'signedIn') {
        setSession(result.identity);
        _dispatch.signedIn(result.identity);
      }
      return result;
    };

    return {
      /** Makes sure the session is known (app start, guards). Never throws. */
      async restoreSession(): Promise<void> {
        try {
          // Cached session if known, else fetched once (was ensureQueryData).
          await _queryClient.query({
            ...sessionQueryOptions(_api),
            staleTime: 'static',
          });
        } catch {
          setSession(null);
        }
      },

      /**
       * Renews the session after a 401: the 15-minute token expired, or an
       * administrator changed this user's role or modules (the old token is
       * refused everywhere, HANDOFF 2026-12-06). `POST Identity/Refresh` hands
       * out new cookies from the refresh token; when it is gone, expired or the
       * account is blocked or deleted, the session ends. The user, or null.
       */
      async refreshSession(): Promise<IdentityDto | null> {
        try {
          const identity = await _api.refresh();
          setSession(identity);
          patchState(store, (state) => ({ renewals: state.renewals + 1 }));
          return identity;
        } catch {
          setSession(null);
          _dispatch.signedOut();
          return null;
        }
      },

      /** Signs in, or returns the next step (2FA, reactivation) without a session. */
      async login(request: SignIn): Promise<SignInResult> {
        return signedIn(await _api.signIn(request));
      },

      /** Asks for the sign-in code by e-mail (always succeeds, whatever the address). */
      requestSignInCode(email: string): Promise<void> {
        return _api.requestSignInCode({ email });
      },

      /** Signs in with the code from the e-mail, or returns the next step (2FA, reactivation). */
      async loginWithCode(
        request: Omit<SignInWithEmailCode, 'language'>,
      ): Promise<SignInResult> {
        return signedIn(
          await _api.signInWithCode({
            ...request,
            language: _preferences.language(),
          }),
        );
      },

      /** Second step of a sign-in with 2FA (D-U5). */
      async completeTwoFactor(request: SignInTwoFactor): Promise<SignInResult> {
        return signedIn(await _api.signInTwoFactor(request));
      },

      /** Brings back a deactivated or deleted account and signs in (D-U8). */
      async reactivate(reactivation: string): Promise<IdentityDto> {
        const identity = await _api.reactivateAccount(reactivation);
        setSession(identity);
        _dispatch.signedIn(identity);
        return identity;
      },

      confirmEmailChange(token: string): Promise<string> {
        return _api.confirmEmailChange(token);
      },

      confirmAccountAction(token: string): Promise<AccountActionDto> {
        return _api.confirmAccountAction(token);
      },

      /**
       * Asks for the registration link (the same request again resends it).
       * The e-mail comes in the language picked in the top bar.
       */
      register(request: Omit<SignUp, 'language'>): Promise<void> {
        return _api.signUp({ language: _preferences.language(), ...request });
      },

      /** Creates the account from the link; does not sign in. */
      completeSignUp(request: Omit<CompleteSignUp, 'language'>): Promise<void> {
        return _api.completeSignUp({
          language: _preferences.language(),
          ...request,
        });
      },

      /** E-mails the link that starts the delayed switch-off of two-step verification. */
      requestTwoFactorDisableLink(email: string): Promise<void> {
        return _api.requestTwoFactorDisableLink(email);
      },

      /** Starts the delayed switch-off from the mailbox link; the request the server accepted. */
      startTwoFactorDisable(
        request: StartTwoFactorDisable,
      ): Promise<TwoFactorDisableStatusDto> {
        return _api.startTwoFactorDisable(request);
      },

      /** Which delay this browser gets (72 h trusted, 14 days otherwise), without starting the request. */
      checkTwoFactorDisable(token: string): Promise<TwoFactorDisableCheckDto> {
        return _api.checkTwoFactorDisable(token);
      },

      /** "Anuluj prośbę" on the page of the used mailbox link: cancels its pending request, answers with the outcome. */
      cancelTwoFactorDisableByLink(
        token: string,
      ): Promise<TwoFactorDisableCheckDto> {
        return _api.cancelTwoFactorDisableByLink(token);
      },

      /** The address of "Napisz do administratora", or null while none is configured. */
      adminContact(): Promise<string | null> {
        return _api.adminContact();
      },

      /** Checks a "To nie ja" link without using it; when it stops working (ISO). */
      checkTwoFactorDisableNotMe(token: string): Promise<string> {
        return _api.checkTwoFactorDisableNotMe(token);
      },

      /** "To nie ja": secures the account (the link works once). */
      confirmTwoFactorDisableNotMe(token: string): Promise<void> {
        return _api.confirmTwoFactorDisableNotMe(token);
      },

      /** Turns off notification e-mails (link from the e-mail); the masked address. */
      unsubscribe(token: string): Promise<string> {
        return _api.unsubscribe(token);
      },

      /** Sends a password reset link; always succeeds for any address. */
      forgotPassword(email: string): Promise<void> {
        return _api.forgotPassword(email);
      },

      /** Asks whether a reset link still works, without using it. 400 InvalidAccountLink when it does not. */
      checkResetPassword(token: string): Promise<ResetPasswordCheckDto> {
        return _api.checkResetPassword(token);
      },

      /** Sets a new password from the e-mail link. Does not sign in. */
      resetPassword(request: ResetPassword): Promise<void> {
        return _api.resetPassword(request);
      },

      /**
       * Signs out. Local state, every cached response of the user and the address
       * remembered for sign-in ("Zapamiętaj mnie": the device may be shared) are
       * cleared even when the request fails.
       */
      async logout(): Promise<void> {
        try {
          await _api.logout();
        } catch {
          // The cookie may already be gone; the user is signed out locally anyway.
        } finally {
          // Global data (session, feature flags) stays cached.
          const global = [authQueryKeys.all()[0], featureFlagsQueryKey()[0]];
          _queryClient.removeQueries({
            predicate: (query) =>
              !global.some((key) => key === query.queryKey[0]),
          });
          writeRememberedLoginEmail(null);
          setSession(null);
          _dispatch.signedOut();
        }
      },
    };
  }),
);

/** Instance type of the store (for parameters and fields). */
export type AuthStore = InstanceType<typeof AuthStore>;
