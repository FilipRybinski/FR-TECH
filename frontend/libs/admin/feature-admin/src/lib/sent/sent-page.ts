import { SkeletonTable } from '@fr-tech/shared/ui';
import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  AdminApi,
  adminQueryKeys,
  sentQueryOptions,
  type SentType,
  ADMIN_PATHS,
} from '@fr-tech/admin/data-access';
import { SnackbarStore } from '@fr-tech/shared/state';
import { injectInfiniteQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import { eventValue } from '../shared/event-value';
import { AdminConfirm } from '../shared/confirm';
import { AdminPageHeader } from '../shared/page-header';
import { sentStatusClass } from '../shared/status';
import { CARD, TAB, TAB_OFF, TAB_ON } from '../shared/styles';
import type { SentItemDto } from '@fr-tech/shared/util-api-contracts/notification/types';

const SEARCH_DELAY_MS = 250;

/** /app/admin/sent (canvas `History`): everything administrators sent, newest first. */
@Component({
  selector: 'app-admin-sent',
  imports: [
    SkeletonTable,
    DatePipe,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
    AdminPageHeader,
  ],
  templateUrl: './sent-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class SentPage {
  private readonly api = inject(AdminApi);
  private readonly queryClient = inject(QueryClient);
  private readonly confirm = inject(AdminConfirm);
  private readonly transloco = inject(TranslocoService);
  private readonly snackbar = inject(SnackbarStore);

  protected readonly tabs: readonly (SentType | null)[] = [
    null,
    'update',
    'admin',
    'direct',
  ];
  protected readonly type = signal<SentType | null>(null);
  protected readonly searchText = signal<string>('');
  private readonly query = signal<string>('');
  private timer: ReturnType<typeof setTimeout> | undefined;

  protected readonly sent = injectInfiniteQuery(() =>
    sentQueryOptions(this.api, { type: this.type(), query: this.query() }),
  );
  protected readonly items = computed<SentItemDto[]>(
    () => this.sent.data()?.pages.flatMap((p) => p.items) ?? [],
  );

  protected readonly paths = ADMIN_PATHS;
  protected readonly card = CARD;
  protected readonly value = eventValue;
  protected readonly statusClass = sentStatusClass;
  protected tabClass(on: boolean): string {
    return `${TAB} ${on ? TAB_ON : TAB_OFF}`;
  }

  protected onSearch(value: string): void {
    this.searchText.set(value);
    clearTimeout(this.timer);
    this.timer = setTimeout(
      () => this.query.set(value.trim()),
      SEARCH_DELAY_MS,
    );
  }

  /** Only public notifications that are still visible can be withdrawn. */
  protected canWithdraw(item: SentItemDto): boolean {
    return item.kind !== 'direct' && !item.withdrawn;
  }

  protected async withdraw(item: SentItemDto): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('admin.sent.withdrawTitle', {
        title: item.title,
      }),
      text: this.transloco.translate('admin.sent.withdrawText'),
      ok: this.transloco.translate('admin.sent.withdraw'),
      destructive: true,
    });
    if (!ok) return;
    await this.api.withdraw(item.id);
    this.snackbar.success(this.transloco.translate('admin.sent.withdrawn'));
    await this.queryClient.invalidateQueries({
      queryKey: [...adminQueryKeys.all(), 'sent'],
    });
  }
}
