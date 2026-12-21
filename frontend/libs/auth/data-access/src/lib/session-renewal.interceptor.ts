import {
  HttpContextToken,
  HttpErrorResponse,
  type HttpEvent,
  type HttpInterceptorFn,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { catchError, from, type Observable, switchMap, throwError } from 'rxjs';

import { AuthApi } from './auth-api';
import { AuthStore } from './auth-store';

/** Set on the repeated request, so one request is renewed at most once. */
const RENEWED = new HttpContextToken<boolean>(() => false);

/** Requests that decide the session themselves: a 401 there is not a stale token. */
const SESSION_REQUESTS =
  /Identity\/(IsAuthorized|SignIn|SignUp|Logout|Refresh)\b/;

/**
 * A 401 while signed in means the 15-minute token expired or went stale (an
 * administrator changed the role or modules, HANDOFF 2026-12-06, D2). Renews
 * the session once with the refresh token (`POST Identity/Refresh`, shared by
 * parallel requests) and repeats the request; when the session is gone, goes
 * to the login page and lets the 401 through. Placed after apiErrorInterceptor,
 * so a renewed request shows no snackbar.
 */
export const sessionRenewalInterceptor: HttpInterceptorFn = (req, next) => {
  const api = inject(AuthApi);
  if (
    req.context.get(RENEWED) ||
    SESSION_REQUESTS.test(req.url) ||
    !api.isApiRequest(req.url)
  ) {
    return next(req);
  }
  const store = inject(AuthStore);
  const router = inject(Router);

  return next(req).pipe(
    catchError((error: unknown): Observable<HttpEvent<unknown>> => {
      if (
        !(error instanceof HttpErrorResponse) ||
        error.status !== 401 ||
        !store.isAuthenticated()
      ) {
        return throwError(() => error);
      }
      return from(renewOnce(store)).pipe(
        switchMap((identity) => {
          if (!identity) {
            void router.navigateByUrl(APP_PATHS.login);
            return throwError(() => error);
          }
          return next(req.clone({ context: req.context.set(RENEWED, true) }));
        }),
      );
    }),
  );
};

let pending: Promise<unknown> | null = null;

/** One renewal for all requests that failed at the same moment. */
function renewOnce(store: AuthStore): Promise<unknown> {
  pending ??= store.refreshSession().finally(() => {
    pending = null;
  });
  return pending;
}
