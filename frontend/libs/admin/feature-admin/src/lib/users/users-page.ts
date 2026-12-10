import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideDownload } from '@ng-icons/lucide';
import {
  ADMIN_LIMITS,
  AdminApi,
  adminQueryKeys,
  type AdminUserFilter,
  type BulkAction,
  userCountsQueryOptions,
  usersQueryOptions,
  ADMIN_PATHS,
} from '@myapp/admin/data-access';
import { SnackbarStore } from '@myapp/shared/state';
import {
  injectInfiniteQuery,
  injectQuery,
  QueryClient,
} from '@tanstack/angular-query';
import { CheckBox, SkeletonTable } from '@myapp/shared/ui';
import {
  ZardSelectComponent,
  ZardSelectItemComponent,
} from '@zard/components/select';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import { eventValue } from '../shared/event-value';
import { AdminConfirm } from '../shared/confirm';
import { AdminPageHeader } from '../shared/page-header';
import { userStatusClass } from '../shared/status';
import { CARD, TAB, TAB_OFF, TAB_ON } from '../shared/styles';
import type { Recipient } from '../compose/recipients';
import type {
  AdminUserListItemDto,
  BulkResultDto,
} from '@myapp/shared/util-api-contracts/identity/types';

const SEARCH_DELAY_MS = 250;
const ROLES: readonly AdminUserListItemDto['role'][] = [
  'User',
  'Administrator',
];

/**
 * /app/admin/users (canvas `Users`): accounts by status, search, role filter,
 * actions on several at once, CSV export. Details: /app/admin/users/:id.
 */
@Component({
  selector: 'app-admin-users',
  imports: [
    SkeletonTable,
    CheckBox,
    ZardSelectComponent,
    ZardSelectItemComponent,
    DatePipe,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardInputComponent,
    AdminPageHeader,
  ],
  viewProviders: [provideIcons({ lucideDownload })],
  templateUrl: './users-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class UsersPage {
  private readonly api = inject(AdminApi);
  private readonly queryClient = inject(QueryClient);
  private readonly confirm = inject(AdminConfirm);
  private readonly transloco = inject(TranslocoService);
  private readonly snackbar = inject(SnackbarStore);
  private readonly router = inject(Router);

  protected readonly tabs: readonly (AdminUserListItemDto['status'] | null)[] =
    [null, 'active', 'pending', 'blocked', 'deactivated', 'deleted'];
  protected readonly roles = ROLES;
  protected readonly status = signal<AdminUserListItemDto['status'] | null>(
    null,
  );
  protected readonly role = signal<AdminUserListItemDto['role'] | null>(null);
  protected readonly searchText = signal<string>('');
  private readonly query = signal<string>('');
  private timer: ReturnType<typeof setTimeout> | undefined;

  protected readonly filter = computed<AdminUserFilter>(() => ({
    query: this.query(),
    status: this.status(),
    role: this.role(),
  }));
  protected readonly users = injectInfiniteQuery(() =>
    usersQueryOptions(this.api, this.filter()),
  );
  protected readonly counts = injectQuery(() =>
    userCountsQueryOptions(this.api),
  );
  protected readonly items = computed<AdminUserListItemDto[]>(
    () => this.users.data()?.pages.flatMap((p) => p.items) ?? [],
  );
  protected readonly total = computed(
    () => this.users.data()?.pages[0]?.total ?? 0,
  );

  protected readonly selectedIds = signal<ReadonlySet<string>>(new Set());
  protected readonly selected = computed(() =>
    this.items().filter((u) => this.selectedIds().has(u.id)),
  );
  protected readonly allSelected = computed(
    () =>
      this.items().length > 0 && this.selected().length === this.items().length,
  );
  protected readonly busy = signal<boolean>(false);
  protected readonly exporting = signal<boolean>(false);

  protected readonly paths = ADMIN_PATHS;
  protected readonly card = CARD;
  protected readonly value = eventValue;
  protected readonly statusClass = userStatusClass;

  protected tabClass(on: boolean): string {
    return `${TAB} ${on ? TAB_ON : TAB_OFF}`;
  }

  protected count(tab: AdminUserListItemDto['status'] | null): number | null {
    const counts = this.counts.data();
    if (!counts) return null;
    return tab === null ? counts.all : (counts[tab] ?? 0);
  }

  protected setStatus(tab: AdminUserListItemDto['status'] | null): void {
    this.status.set(tab);
    this.selectedIds.set(new Set());
  }

  protected setRole(value: string | string[]): void {
    this.role.set(ROLES.find((r) => r === value) ?? null);
    this.selectedIds.set(new Set());
  }

  protected onSearch(value: string): void {
    this.searchText.set(value);
    clearTimeout(this.timer);
    this.timer = setTimeout(
      () => this.query.set(value.trim()),
      SEARCH_DELAY_MS,
    );
  }

  protected toggle(id: string): void {
    this.selectedIds.update((ids) => {
      const next = new Set(ids);
      if (next.has(id)) next.delete(id);
      else if (next.size < ADMIN_LIMITS.bulk) next.add(id);
      return next;
    });
  }

  protected toggleAll(): void {
    this.selectedIds.set(
      this.allSelected()
        ? new Set()
        : new Set(
            this.items()
              .slice(0, ADMIN_LIMITS.bulk)
              .map((u) => u.id),
          ),
    );
  }

  protected clear(): void {
    this.selectedIds.set(new Set());
  }

  /** "Wyślij wiadomość": the composer with the chosen people as recipients. */
  protected message(users: readonly AdminUserListItemDto[]): void {
    const recipients: Recipient[] = users.map((u) => ({
      id: u.id,
      name: `${u.name} ${u.surname}`.trim(),
      email: u.email,
    }));
    void this.router.navigate([ADMIN_PATHS.compose], {
      queryParams: { type: 'direct' },
      state: { recipients },
    });
  }

  protected async confirmOne(user: AdminUserListItemDto): Promise<void> {
    await this.run(async () => {
      await this.api.confirmEmail(user.id);
      this.snackbar.success(
        this.transloco.translate('admin.actions.done.confirm'),
      );
    });
  }

  protected async restoreOne(user: AdminUserListItemDto): Promise<void> {
    await this.run(async () => {
      await this.api.restore(user.id);
      this.snackbar.success(
        this.transloco.translate('admin.actions.done.restore'),
      );
    });
  }

  /** "Potwierdź wszystkie" in the banner: the unconfirmed accounts, up to 100 at once. */
  protected async confirmAllPending(): Promise<void> {
    await this.run(async () => {
      const page = await this.api.listUsers(
        { query: '', status: 'pending', role: null },
        null,
        ADMIN_LIMITS.bulk,
      );
      if (page.items.length > 0) {
        this.report(
          await this.api.bulk(
            'confirm-email',
            page.items.map((u) => u.id),
          ),
        );
      }
    });
  }

  protected async bulk(action: BulkAction): Promise<void> {
    const users = this.selected();
    if (users.length === 0) return;
    if (action === 'delete' || action === 'block') {
      const key = action === 'delete' ? 'deleteManyTitle' : 'blockManyTitle';
      const ok = await this.confirm.ask({
        title: this.transloco.translate(`admin.actions.${key}`, {
          count: users.length,
        }),
        text: this.transloco.translate(
          action === 'delete'
            ? 'admin.actions.deleteText'
            : 'admin.actions.blockManyText',
        ),
        ok: this.transloco.translate(
          action === 'delete'
            ? 'admin.actions.deleteShort'
            : 'admin.actions.blockShort',
        ),
        destructive: true,
      });
      if (!ok) return;
    }
    await this.run(async () => {
      const block =
        action === 'block'
          ? { until: null, reason: null, showReason: false }
          : undefined;
      this.report(
        await this.api.bulk(
          action,
          users.map((u) => u.id),
          block,
        ),
      );
      this.clear();
    });
  }

  protected async exportCsv(): Promise<void> {
    this.exporting.set(true);
    try {
      const blob = await this.api.exportUsers(this.filter());
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = 'uzytkownicy.csv';
      a.click();
      URL.revokeObjectURL(url);
    } finally {
      this.exporting.set(false);
    }
  }

  private report(result: BulkResultDto): void {
    if (result.succeeded.length > 0) {
      this.snackbar.success(
        this.transloco.translate('admin.users.bulkDone', {
          count: result.succeeded.length,
        }),
      );
    }
    const [first] = result.failed;
    if (first) {
      this.snackbar.warning(
        this.transloco.translate('admin.users.bulkFailed', {
          count: result.failed.length,
          reason: first.reason,
        }),
      );
    }
  }

  /** Runs an action, then reloads the list and the counters. Errors: global snackbar. */
  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    try {
      await action();
    } catch {
      // The API error interceptor already showed the reason.
    } finally {
      this.busy.set(false);
      await this.queryClient.invalidateQueries({
        queryKey: [...adminQueryKeys.all(), 'users'],
      });
    }
  }
}
