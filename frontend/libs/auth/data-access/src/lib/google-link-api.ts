import { HttpClient, type HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { API_BASE_URL, apiUrl, errorToast } from '@fr-tech/shared/util-config';
import { zGoogleLinkDto } from '@fr-tech/shared/util-api-contracts/identity/zod';
import { firstValueFrom } from 'rxjs';

/**
 * The page shows its own messages for 4xx (expired, used) and for a lost
 * connection ("Nie udało się połączyć"), so the global snackbar stays quiet.
 */
const QUIET: HttpContext = errorToast('none');

/** What the page of a pending Google connection may show (docs/ARCHITECTURE.md § 3.2 D-U6). */
export interface GoogleLink {
  /** `ready`, `expired` (more than 10 minutes) or `unavailable` (another browser, used, or none). */
  state: 'ready' | 'expired' | 'unavailable';
  /** The address of the account and of the Google account (`ready` only). */
  email: string | null;
  /** The account can confirm with a password (`ready` only). */
  hasPassword: boolean | null;
}

/**
 * Identity: the Google address already has an account (mockup group B). The request lives in a cookie of this browser; the
 * owner signs in the usual way and then confirms or declines.
 */
@Service()
export class GoogleLinkApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  private url(path: string): string {
    return apiUrl(this.baseUrl, path);
  }

  /** The state of the request of this browser; never an error for a missing or foreign one. */
  async get(): Promise<GoogleLink> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Identity/Google/Link'), {
        context: QUIET,
      }),
    );
    const dto = zGoogleLinkDto.parse(body);
    const state =
      dto.state === 'ready' || dto.state === 'expired'
        ? dto.state
        : 'unavailable';
    return { state, email: dto.email, hasPassword: dto.hasPassword };
  }

  /** "Połącz z Google" after a sign-in made after the request. 400 GOOGLE_LINK_EXPIRED / GOOGLE_LINK_UNAVAILABLE. */
  async confirm(): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/Google/Link/Confirm'),
        {},
        { context: QUIET },
      ),
    );
  }

  /** "Nie teraz": the request is used up, nothing is connected. */
  async decline(): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/Google/Link/Decline'),
        {},
        { context: QUIET },
      ),
    );
  }
}
