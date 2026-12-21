import { SkeletonTable } from '@fr-tech/shared/ui';
import { DatePipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  AdminApi,
  emailDeliveriesQueryOptions,
} from '@fr-tech/admin/data-access';
import type { MailgunDeliveryDto } from '@fr-tech/shared/util-api-contracts/mailer/types';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import type { AdminKey } from '../admin-keys';
import { AdminPageHeader } from '../shared/page-header';
import { CARD } from '../shared/styles';

@Component({
  selector: 'app-email-deliveries-page',
  imports: [
    AdminPageHeader,
    DatePipe,
    SkeletonTable,
    TranslocoDirective,
    ZardButtonComponent,
  ],
  templateUrl: './email-deliveries-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class EmailDeliveriesPage {
  private readonly api = inject(AdminApi);

  protected readonly deliveries = injectQuery(() =>
    emailDeliveriesQueryOptions(this.api),
  );
  protected readonly card = CARD;

  protected readonly statusKeys: Record<
    MailgunDeliveryDto['status'],
    AdminKey
  > = {
    delivered: 'admin.emailDeliveries.delivered',
    temporary_fail: 'admin.emailDeliveries.temporaryError',
    permanent_fail: 'admin.emailDeliveries.permanentError',
  };
}
