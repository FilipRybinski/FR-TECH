import { addHours } from 'date-fns';
import { DatePipe } from '@angular/common';
import {
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  ADMIN_LIMITS,
  ADMIN_MODULES,
  AdminApi,
  adminQueryKeys,
  auditQueryOptions,
  userQueryOptions,
  ADMIN_PATHS,
} from '@fr-tech/admin/data-access';
import { AuthStore } from '@fr-tech/auth/data-access';
import { SnackbarStore } from '@fr-tech/shared/state';
import {
  injectInfiniteQuery,
  injectQuery,
  QueryClient,
} from '@tanstack/angular-query';
import { CheckBox, SkeletonList, SkeletonPage } from '@fr-tech/shared/ui';
import {
  ZardSelectComponent,
  ZardSelectItemComponent,
} from '@zard/components/select';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';
import { ZardTextareaComponent } from '@zard/components/textarea';

import { eventValue } from '../shared/event-value';
import type { Recipient } from '../compose/recipients';
import { AdminConfirm } from '../shared/confirm';
import { AdminPageHeader } from '../shared/page-header';
import { userStatusClass } from '../shared/status';
import { CARD, FIELD_LABEL } from '../shared/styles';
import type {
  AdminUserDto,
  AdminUserListItemDto,
  AuditEntryDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';

export type BlockDuration = 'day' | 'week' | 'month' | 'forever';

const DURATIONS: readonly BlockDuration[] = ['day', 'week', 'month', 'forever'];
const DURATION_DAYS: Readonly<
  Record<Exclude<BlockDuration, 'forever'>, number>
> = { day: 1, week: 7, month: 30 };
const ROLES: readonly AdminUserListItemDto['role'][] = [
  'User',
  'Administrator',
];

/** End of a block chosen from the list, ISO in UTC; null = indefinitely. */
export function blockUntil(duration: BlockDuration, now: Date): string | null {
  return duration === 'forever'
    ? null
    : addHours(now, DURATION_DAYS[duration] * 24).toISOString();
}

/** One line of "Historia zmian". */
export interface AuditLine {
  id: string;
  key: string;
  params: Record<string, string>;
  actor: string | null;
  at: string;
}

const KNOWN_ACTIONS: ReadonlySet<string> = new Set([
  'account-created',
  'email-confirmed',
  'email-confirmed-by-admin',
  'confirmation-resent',
  'role-changed',
  'modules-changed',
  'blocked',
  'unblocked',
  'block-expired',
  'deleted',
  'restored',
  'two-factor-disabled',
]);

/** A value of the entry's `details` object (JSON of any shape in the contract). */
function detail(entry: AuditEntryDto, key: string): unknown {
  const { details } = entry;
  return typeof details === 'object' && details !== null
    ? Reflect.get(details, key)
    : undefined;
}

/** Translation key and parameters of an audit entry (unknown actions are shown by name). */
export function auditLine(entry: AuditEntryDto): AuditLine {
  const known = KNOWN_ACTIONS.has(entry.action);
  const text = (value: unknown): string =>
    typeof value === 'string' ? value : '';
  const params: Record<string, string> = known
    ? { from: text(detail(entry, 'from')), to: text(detail(entry, 'to')) }
    : { action: entry.action };
  return {
    id: entry.id,
    key: known ? `admin.audit.${entry.action}` : 'admin.audit.other',
    params,
    actor: entry.actor?.email ?? null,
    at: entry.at,
  };
}

/** /app/admin/users/:id (canvas `UserDetail`). */
@Component({
  selector: 'app-admin-user-detail',
  imports: [
    SkeletonList,
    SkeletonPage,
    CheckBox,
    ZardSelectComponent,
    ZardSelectItemComponent,
    DatePipe,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
    ZardTextareaComponent,
    AdminPageHeader,
  ],
  templateUrl: './user-detail-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class UserDetailPage {
  private readonly api = inject(AdminApi);
  private readonly queryClient = inject(QueryClient);
  private readonly confirm = inject(AdminConfirm);
  private readonly transloco = inject(TranslocoService);
  private readonly snackbar = inject(SnackbarStore);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthStore);

  /** Route parameter `:id`. */
  readonly id = input.required<string>();

  protected readonly user = injectQuery(() =>
    userQueryOptions(this.api, this.id()),
  );
  protected readonly audit = injectInfiniteQuery(() =>
    auditQueryOptions(this.api, this.id()),
  );
  protected readonly history = computed<AuditLine[]>(
    () => this.audit.data()?.pages.flatMap((p) => p.items.map(auditLine)) ?? [],
  );

  protected readonly isSelf = computed(
    () => this.auth.user()?.id === this.id(),
  );
  /** The e-mail address is the only identity of an account (D-U2). */
  protected readonly accountLabel = computed(
    () => this.user.data()?.email ?? '',
  );

  protected readonly roles = ROLES;
  protected readonly role = linkedSignal<AdminUserListItemDto['role']>(
    () => this.user.data()?.role ?? 'User',
  );
  protected readonly modules = ADMIN_MODULES;
  protected readonly denied = linkedSignal<ReadonlySet<string>>(
    () => new Set(this.user.data()?.deniedModules ?? []),
  );
  protected readonly modulesChanged = computed(() => {
    const saved = new Set(this.user.data()?.deniedModules ?? []);
    const now = this.denied();
    return saved.size !== now.size || [...now].some((m) => !saved.has(m));
  });

  protected readonly durations = DURATIONS;
  protected readonly duration = signal<BlockDuration>('week');
  protected readonly reason = signal<string>('');
  protected readonly showReason = signal<boolean>(true);
  protected readonly deleteText = signal<string>('');
  protected readonly busy = signal<boolean>(false);

  protected readonly limits = ADMIN_LIMITS;
  protected readonly card = CARD;
  protected readonly value = eventValue;
  protected readonly label = FIELD_LABEL;
  protected readonly statusClass = userStatusClass;
  protected readonly usersPath = ADMIN_PATHS.users;

  protected setDuration(value: string | string[]): void {
    this.duration.set(DURATIONS.find((d) => d === value) ?? 'week');
  }

  protected toggleModule(module: string): void {
    this.denied.update((set) => {
      const next = new Set(set);
      if (next.has(module)) next.delete(module);
      else next.add(module);
      return next;
    });
  }

  protected resetModules(user: AdminUserDto): void {
    this.denied.set(new Set(user.deniedModules));
  }

  protected message(user: AdminUserDto): void {
    const recipients: Recipient[] = [{ id: user.id, email: user.email }];
    void this.router.navigate([ADMIN_PATHS.compose], {
      queryParams: { type: 'direct' },
      state: { recipients },
    });
  }

  protected confirmEmail(): Promise<void> {
    return this.act('confirm', async () => {
      await this.api.confirmEmail(this.id());
      return null;
    });
  }

  protected resend(): Promise<void> {
    return this.act('resend', async () => {
      await this.api.resendConfirmation(this.id());
      return null;
    });
  }

  protected async saveRole(): Promise<void> {
    const role = this.role();
    if (role === 'Administrator') {
      const ok = await this.confirm.ask({
        title: this.transloco.translate('admin.detail.grantTitle'),
        text: this.transloco.translate('admin.detail.grantText', {
          name: this.accountLabel(),
        }),
        ok: this.transloco.translate('admin.detail.grant'),
      });
      if (!ok) return;
    }
    await this.act('role', () => this.api.changeRole(this.id(), role));
  }

  protected saveModules(): Promise<void> {
    return this.act('modules', () =>
      this.api.setModules(this.id(), [...this.denied()]),
    );
  }

  protected async block(): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('admin.detail.blockConfirmTitle', {
        name: this.accountLabel(),
      }),
      text: this.transloco.translate('admin.detail.blockConfirmText', {
        name: this.accountLabel(),
      }),
      ok: this.transloco.translate('admin.actions.blockShort'),
      destructive: true,
    });
    if (!ok) return;
    const reason = this.reason().trim();
    await this.act('block', () =>
      this.api.block(this.id(), {
        until: blockUntil(this.duration(), new Date()),
        reason: reason || null,
        showReason: reason ? this.showReason() : false,
      }),
    );
    this.reason.set('');
  }

  protected unblock(): Promise<void> {
    return this.act('unblock', () => this.api.unblock(this.id()));
  }

  protected canDelete(user: AdminUserDto): boolean {
    return this.deleteText().trim().toLowerCase() === user.email.toLowerCase();
  }

  protected async remove(): Promise<void> {
    await this.act('delete', async () => {
      await this.api.deleteUser(this.id());
      return null;
    });
    this.deleteText.set('');
  }

  protected async disableTwoFactor(): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('admin.detail.disableTwoFactor'),
      text: this.transloco.translate('admin.detail.disableTwoFactorText', {
        name: this.accountLabel(),
      }),
      ok: this.transloco.translate('admin.detail.disableTwoFactor'),
      destructive: true,
    });
    if (ok)
      await this.act('disableTwoFactor', () =>
        this.api.disableTwoFactor(this.id()),
      );
  }

  protected restore(): Promise<void> {
    return this.act('restore', () => this.api.restore(this.id()));
  }

  /**
   * Runs an action, shows its success, puts the returned account into the cache
   * (or reloads it) and refreshes the list and the history. Errors: global snackbar.
   */
  private async act(
    done: string,
    action: () => Promise<AdminUserDto | null>,
  ): Promise<void> {
    this.busy.set(true);
    try {
      const updated = await action();
      if (updated) {
        this.queryClient.setQueryData(adminQueryKeys.user(this.id()), updated);
      } else {
        await this.queryClient.invalidateQueries({
          queryKey: adminQueryKeys.user(this.id()),
          exact: true,
        });
      }
      this.snackbar.success(
        this.transloco.translate(`admin.actions.done.${done}`),
      );
    } catch {
      // The API error interceptor already showed the reason.
    } finally {
      this.busy.set(false);
      void this.queryClient.invalidateQueries({
        queryKey: adminQueryKeys.audit(this.id()),
      });
      void this.queryClient.invalidateQueries({
        queryKey: [...adminQueryKeys.all(), 'users'],
      });
    }
  }
}
