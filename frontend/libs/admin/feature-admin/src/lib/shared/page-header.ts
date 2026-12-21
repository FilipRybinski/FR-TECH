import { ADMIN_PATHS } from '@fr-tech/admin/data-access';
import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';

import type { AdminKey } from '../admin-keys';

/**
 * Breadcrumb ("Panel administratora / …"), heading and lead of an admin page;
 * buttons on the right come as content.
 */
@Component({
  selector: 'app-admin-page-header',
  imports: [RouterLink, TranslocoDirective],
  template: `
    <header
      *transloco="let t"
      class="flex flex-wrap items-end justify-between gap-4"
    >
      <div class="flex min-w-0 flex-col gap-1.5">
        <nav
          [attr.aria-label]="t('admin.breadcrumb')"
          class="text-[0.8125rem] text-muted-foreground"
        >
          <a
            [routerLink]="homePath"
            class="hover:text-foreground hover:underline"
            >{{ t('admin.breadcrumb') }}</a
          >
          @if (crumb(); as c) {
            <span aria-hidden="true"> / </span>
            @if (crumbLink(); as link) {
              <a
                [routerLink]="link"
                class="hover:text-foreground hover:underline"
                >{{ t(c) }}</a
              >
            } @else {
              <span>{{ t(c) }}</span>
            }
          }
          @if (current(); as name) {
            <span aria-hidden="true"> / </span>
            <span aria-current="page">{{ name }}</span>
          }
        </nav>
        <h1
          class="m-0 text-[1.875rem] leading-tight font-bold tracking-[-0.02em]"
        >
          {{ heading() ?? t(title()) }}
        </h1>
        @if (lead(); as l) {
          <p class="m-0 text-[0.9375rem] leading-normal text-muted-foreground">
            {{ t(l) }}
          </p>
        }
      </div>
      <div class="flex flex-wrap items-center gap-2.5">
        <ng-content />
      </div>
    </header>
  `,
})
export class AdminPageHeader {
  readonly title = input.required<AdminKey>();
  /** Heading text instead of the translated title (e.g. the user's name). */
  readonly heading = input<string | null>(null);
  readonly lead = input<AdminKey | null>(null);
  readonly crumb = input<AdminKey | null>(null);
  readonly crumbLink = input<string | null>(null);
  readonly current = input<string | null>(null);

  protected readonly homePath = ADMIN_PATHS.home;
}
