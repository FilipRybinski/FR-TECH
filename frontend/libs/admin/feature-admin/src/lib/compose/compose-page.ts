import { startOfToday } from 'date-fns';
import { ZardSpinnerComponent } from '@zard/components/spinner';
import {
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validateStandardSchema,
} from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import {
  ADMIN_LIMITS,
  AdminApi,
  adminQueryKeys,
  ADMIN_PATHS,
} from '@myapp/admin/data-access';
import { PreferencesStore } from '@myapp/shared/state';
import { DateTimeField } from '@myapp/shared/ui/date-time';
import { fieldErrorKey } from '@myapp/shared/util-i18n';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardCheckboxComponent } from '@zard/components/checkbox';
import { ZardInputComponent } from '@zard/components/input';
import { ZardTextareaComponent } from '@zard/components/textarea';

import { type AdminKey, isAdminKey } from '../admin-keys';
import { eventValue } from '../shared/event-value';
import { AdminConfirm } from '../shared/confirm';
import { AdminPageHeader } from '../shared/page-header';
import { CARD, FIELD_LABEL } from '../shared/styles';
import { composeSchema, type ComposeModel } from './compose-schema';
import { type Recipient, recipientsFromState } from './recipients';
import type { DirectBatchResultDto } from '@myapp/shared/util-api-contracts/notification/types';

export type ComposeType = 'direct' | 'update' | 'admin';

const TYPES: readonly ComposeType[] = ['direct', 'update', 'admin'];

/** Typing pauses this long before the user search runs. */
const SEARCH_DELAY_MS = 250;

interface Done {
  type: ComposeType;
  result: DirectBatchResultDto | null;
}

/**
 * /app/admin/messages/new (canvas `Compose`): a personal message to chosen
 * users (`direct/batch`) or a notification for everybody (update /
 * announcement). The preview shows the notification as the bell will.
 */
@Component({
  selector: 'app-admin-compose',
  imports: [
    ZardSpinnerComponent,
    DateTimeField,
    FormField,
    FormRoot,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardCheckboxComponent,
    ZardInputComponent,
    ZardTextareaComponent,
    AdminPageHeader,
  ],
  viewProviders: [provideIcons({ lucideX })],
  templateUrl: './compose-page.html',
  host: { class: 'flex flex-col gap-6' },
})
export class ComposePage {
  private readonly api = inject(AdminApi);
  private readonly queryClient = inject(QueryClient);
  private readonly confirm = inject(AdminConfirm);
  private readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);

  /** `?type=` from the cards of the admin home. */
  readonly type = input<string | undefined>(undefined);

  protected readonly selected = linkedSignal<ComposeType>(() => {
    const requested = this.type();
    return TYPES.find((t) => t === requested) ?? 'direct';
  });
  protected readonly types = TYPES;
  protected readonly isDirect = computed(() => this.selected() === 'direct');
  protected readonly limits = ADMIN_LIMITS;
  protected readonly card = CARD;
  protected readonly value = eventValue;
  protected readonly label = FIELD_LABEL;
  protected readonly paths = ADMIN_PATHS;
  protected readonly locale = inject(PreferencesStore).language;
  /** Days before today cannot be picked for "Widoczne do". */
  protected readonly today = startOfToday();

  protected readonly recipients = signal<Recipient[]>(
    recipientsFromState(globalThis.history?.state),
  );
  protected readonly recipientsError = signal<boolean>(false);
  protected readonly done = signal<Done | null>(null);

  protected readonly searchText = signal<string>('');
  private readonly searchTerm = signal<string>('');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  protected readonly search = injectQuery(() => {
    const term = this.searchTerm();
    return {
      queryKey: [...adminQueryKeys.all(), 'search', term],
      queryFn: () =>
        this.api.listUsers({ query: term, status: null, role: null }, null, 8),
      enabled: term.length >= 2,
    };
  });
  protected readonly suggestions = computed(() => {
    const chosen = new Set(this.recipients().map((r) => r.id));
    return (this.search.data()?.items ?? []).filter((u) => !chosen.has(u.id));
  });

  protected readonly model = signal<ComposeModel>(this.emptyModel());

  protected readonly form = form(
    this.model,
    (path) => validateStandardSchema(path, composeSchema),
    {
      submission: {
        action: async () => {
          await this.send();
          return undefined;
        },
      },
    },
  );

  protected readonly previewLabel = computed<AdminKey>(() => {
    switch (this.selected()) {
      case 'update':
        return 'admin.kinds.update';
      case 'admin':
        return 'admin.kinds.announcement';
      default:
        return 'admin.kinds.direct';
    }
  });

  protected error(
    name: 'title' | 'text' | 'link' | 'expires',
  ): AdminKey | null {
    return fieldErrorKey(
      this.form[name](),
      isAdminKey,
      'admin.compose.required',
    );
  }

  protected onSearch(value: string): void {
    this.searchText.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(
      () => this.searchTerm.set(value.trim()),
      SEARCH_DELAY_MS,
    );
  }

  protected add(user: {
    id: string;
    name: string;
    surname: string;
    email: string;
  }): void {
    if (this.recipients().length >= ADMIN_LIMITS.recipients) return;
    this.recipients.update((list) => [
      ...list,
      {
        id: user.id,
        name: `${user.name} ${user.surname}`.trim(),
        email: user.email,
      },
    ]);
    this.recipientsError.set(false);
    this.onSearch('');
  }

  protected remove(id: string): void {
    this.recipients.update((list) => list.filter((r) => r.id !== id));
  }

  /** Back to an empty form ("Napisz kolejną"). */
  protected again(): void {
    this.done.set(null);
    this.recipients.set([]);
    this.model.set(this.emptyModel());
    this.form().reset();
  }

  private async send(): Promise<void> {
    const type = this.selected();
    const { title, text, link, expires, sendEmail } = this.model();
    const cleanLink = link.trim() || null;

    if (type === 'direct') {
      if (this.recipients().length === 0) {
        this.recipientsError.set(true);
        return;
      }
      const result = await this.api.sendDirectBatch({
        recipientIds: this.recipients().map((r) => r.id),
        title: title.trim(),
        text: text.trim(),
        link: cleanLink,
        sendEmail,
      });
      this.finish({ type, result });
      return;
    }

    const confirmed = await this.confirm.ask({
      title: this.transloco.translate('admin.compose.confirmTitle'),
      text: this.transloco.translate('admin.compose.confirmText'),
      ok: this.transloco.translate(`admin.compose.send.${type}`),
    });
    if (!confirmed) return;
    await this.api.createAnnouncement({
      type,
      title: title.trim(),
      text: text.trim(),
      link: cleanLink,
      expiresAt: expires ? new Date(expires).toISOString() : null,
    });
    this.finish({ type, result: null });
  }

  private finish(done: Done): void {
    void this.queryClient.invalidateQueries({
      queryKey: [...adminQueryKeys.all(), 'sent'],
    });
    this.done.set(done);
  }

  private emptyModel(): ComposeModel {
    return { title: '', text: '', link: '', expires: '', sendEmail: true };
  }

  /** Opens "Wysłane". */
  protected toSent(): void {
    void this.router.navigateByUrl(ADMIN_PATHS.sent);
  }
}
