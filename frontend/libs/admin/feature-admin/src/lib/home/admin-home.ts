import { SkeletonList } from '@fr-tech/shared/ui';
import { DatePipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowRight,
  lucideMegaphone,
  lucideSend,
  lucideSparkles,
  lucideUsers,
} from '@ng-icons/lucide';
import {
  AdminApi,
  recentSentQueryOptions,
  userCountsQueryOptions,
  ADMIN_PATHS,
} from '@fr-tech/admin/data-access';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import type { AdminKey } from '../admin-keys';
import { AdminPageHeader } from '../shared/page-header';
import { sentStatusClass } from '../shared/status';
import { CARD, LINK } from '../shared/styles';

interface StartCard {
  type: 'update' | 'admin' | 'direct';
  icon: string;
  audience: AdminKey;
  title: AdminKey;
  text: AdminKey;
  action: AdminKey;
}

/** /app/admin: what to send (three cards), recently sent, who sees what. Design: canvas `Main`. */
@Component({
  selector: 'app-admin-home',
  imports: [
    SkeletonList,
    DatePipe,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    AdminPageHeader,
  ],
  viewProviders: [
    provideIcons({
      lucideArrowRight,
      lucideMegaphone,
      lucideSend,
      lucideSparkles,
      lucideUsers,
    }),
  ],
  templateUrl: './admin-home.html',
  host: { class: 'flex flex-col gap-6' },
})
export class AdminHome {
  private readonly api = inject(AdminApi);

  protected readonly recent = injectQuery(() =>
    recentSentQueryOptions(this.api),
  );
  protected readonly counts = injectQuery(() =>
    userCountsQueryOptions(this.api),
  );

  protected readonly paths = ADMIN_PATHS;
  protected readonly card = CARD;
  protected readonly link = LINK;
  protected readonly statusClass = sentStatusClass;

  protected readonly cards: readonly StartCard[] = [
    {
      type: 'update',
      icon: 'lucideSparkles',
      audience: 'admin.home.audienceAll',
      title: 'admin.home.update.title',
      text: 'admin.home.update.text',
      action: 'admin.home.update.action',
    },
    {
      type: 'admin',
      icon: 'lucideMegaphone',
      audience: 'admin.home.audienceAll',
      title: 'admin.home.announcement.title',
      text: 'admin.home.announcement.text',
      action: 'admin.home.announcement.action',
    },
    {
      type: 'direct',
      icon: 'lucideSend',
      audience: 'admin.home.audienceChosen',
      title: 'admin.home.direct.title',
      text: 'admin.home.direct.text',
      action: 'admin.home.direct.action',
    },
  ];
}
