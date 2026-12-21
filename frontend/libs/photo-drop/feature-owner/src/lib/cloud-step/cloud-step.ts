import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { SkeletonList } from '@fr-tech/shared/ui';
import { DOCUMENT } from '@angular/common';
import {
  Component,
  computed,
  effect,
  inject,
  input,
  model,
  output,
  signal,
} from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  PhotoDropApi,
  providersQueryOptions,
} from '@fr-tech/photo-drop/data-access';
import { TestSteps } from '@fr-tech/photo-drop/ui';
import { formatBytes } from '@fr-tech/photo-drop/util-upload';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';
import {
  ZardSelectComponent,
  ZardSelectItemComponent,
} from '@zard/components/select';

import { CloudGuidePage } from '../guide/cloud-guide-page';
import { isPhotoDropKey, type PhotoDropKey } from '../photo-drop-keys';
import { ConnectionTestRunner } from '../shared/connection-test';
import { errorKey } from '../shared/errors';
import { eventValue, intlLocale } from '../shared/format';
import {
  CARD,
  CHOICE,
  CHOICE_OFF,
  CHOICE_ON,
  FIELD_LABEL,
  HINT,
} from '../shared/styles';
import { isValidFolderName } from '../shared/folder-name';
import type {
  PendingConnectionDto,
  ProviderDto,
  TestResultDto,
} from '@fr-tech/shared/util-api-contracts/photodrop/types';

type FolderMode = 'new' | 'existing';

/**
 * Step 2 of the wizard (`EventCreate` "Gdzie mają trafiać zdjęcia?", § 3.3,
 * § 4.7): the clouds enabled on the backend, OAuth by redirect, the folder,
 * free space and the mandatory connection test. The parent reads `tested`.
 */
@Component({
  selector: 'app-cloud-step',
  imports: [
    ZardSkeletonComponent,
    SkeletonList,
    ZardSelectComponent,
    ZardSelectItemComponent,
    CloudGuidePage,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
    TestSteps,
  ],
  providers: [ConnectionTestRunner],
  templateUrl: './cloud-step.html',
  host: { class: 'flex flex-col gap-5' },
})
export class CloudStep {
  private readonly api = inject(PhotoDropApi);
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);
  protected readonly runner = inject(ConnectionTestRunner);

  /** Folder name of a new folder (the event name). */
  readonly eventName = input.required<string>();
  /** Where the cloud sends the user back (`/app/photo-drop/...`). */
  readonly returnTo = input.required<string>();
  /** Reconnecting an existing event (reopen, change cloud). */
  readonly eventId = input<string | null>(null);
  /** `?error=` after the consent screen. */
  readonly oauthError = input<string | null>(null);
  /** Before the redirect: the parent saves its draft. */
  readonly leaving = output<void>();
  /** The pending connection of the wizard (`?pendingConnectionId=`). */
  readonly pendingId = model<string | null>(null);
  /** Last test result (ok or not); null = not tested since the last change. */
  readonly tested = model<TestResultDto | null>(null);

  protected readonly providers = injectQuery(() =>
    providersQueryOptions(this.api),
  );
  protected readonly connection = signal<PendingConnectionDto | null>(null);
  protected readonly expired = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<PhotoDropKey | null>(null);
  protected readonly folderMode = signal<FolderMode>('new');
  protected readonly folderId = signal<string>('');
  protected readonly folderName = signal<string>('');
  protected readonly folders = injectQuery(() => {
    const id = this.connection()?.id ?? '';
    return {
      queryKey: ['photo-drop', 'pending', id, 'folders'],
      queryFn: () => this.api.folders(id),
      enabled: id !== '' && this.folderMode() === 'existing',
    };
  });
  protected readonly quota = injectQuery(() => {
    const id = this.connection()?.id ?? '';
    return {
      queryKey: ['photo-drop', 'pending', id, 'quota'],
      queryFn: () => this.api.quota(id),
      enabled: id !== '',
    };
  });

  protected readonly label = FIELD_LABEL;
  protected readonly hint = HINT;
  protected readonly card = CARD;

  protected readonly oauthErrorKey = computed<PhotoDropKey | null>(() => {
    const code = this.oauthError();
    if (!code) return null;
    const key = `photoDrop.wizard.cloud.errors.${code}`;
    return isPhotoDropKey(key)
      ? key
      : 'photoDrop.wizard.cloud.errors.OAUTH_FAILED';
  });
  protected readonly folderSaved = computed(
    () => this.connection()?.folder ?? null,
  );
  protected readonly canTest = computed(
    () => this.folderSaved() !== null && !this.runner.running(),
  );
  protected readonly quotaText = computed(() => {
    const q = this.quota.data();
    if (!q) return null;
    const lang = intlLocale(this.transloco.getActiveLang());
    if (q.limitBytes === null)
      return this.transloco.translate('photoDrop.wizard.cloud.quotaUnknown');
    return this.transloco.translate('photoDrop.wizard.cloud.quota', {
      free: formatBytes(Math.max(q.limitBytes - q.usedBytes, 0), lang),
      total: formatBytes(q.limitBytes, lang),
    });
  });

  constructor() {
    effect(() => {
      const id = this.pendingId();
      if (id && this.connection()?.id !== id) void this.load(id);
      if (!id) this.connection.set(null);
    });
    effect(() => {
      if (!this.folderSaved() && !this.folderName())
        this.folderName.set(this.eventName().trim());
    });
  }

  protected choice(on: boolean): string {
    return `${CHOICE} ${on ? CHOICE_ON : CHOICE_OFF}`;
  }

  protected providerName(key: ProviderDto['key']): string {
    return this.transloco.translate(`photoDrop.providers.${key}`);
  }

  protected rootPath(key: ProviderDto['key']): string {
    return this.transloco.translate(`photoDrop.folderRoot.${key}`);
  }

  protected pickFolder(id: string | string[]): void {
    if (typeof id === 'string') this.folderId.set(id);
  }

  protected value(event: Event): string {
    return eventValue(event);
  }

  protected async connect(provider: ProviderDto['key']): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const url = await this.api.startConnection(
        provider,
        this.returnTo(),
        this.eventId() ?? undefined,
      );
      this.leaving.emit();
      this.document.location.href = url;
    } catch (error) {
      this.error.set(errorKey(error));
      this.busy.set(false);
    }
  }

  /** "Zmień chmurę": the consent is revoked, the wizard goes back to the list. */
  protected async change(): Promise<void> {
    const id = this.pendingId();
    this.pendingId.set(null);
    this.tested.set(null);
    this.runner.reset();
    if (id) await this.api.cancelConnection(id).catch(() => undefined);
  }

  protected async saveFolder(): Promise<void> {
    const connection = this.connection();
    if (!connection) return;
    const mode = this.folderMode();
    const existing = (this.folders.data() ?? []).find(
      (f) => f.id === this.folderId(),
    );
    if (mode === 'existing' && !existing) return;
    const name =
      existing?.name ?? (this.folderName().trim() || this.eventName().trim());
    if (!existing && !isValidFolderName(name)) {
      this.error.set('photoDrop.errors.INVALID_FOLDER_NAME');
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      const updated = await this.api.setFolder(connection.id, {
        mode,
        folderId: existing?.id ?? null,
        name,
      });
      this.connection.set(updated);
      this.tested.set(null);
      this.runner.reset();
    } catch (error) {
      this.error.set(errorKey(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async test(): Promise<void> {
    const id = this.connection()?.id;
    if (!id) return;
    this.error.set(null);
    try {
      this.tested.set(await this.runner.run({ kind: 'pending', id }));
    } catch (error) {
      this.error.set(errorKey(error));
    }
  }

  private async load(id: string): Promise<void> {
    try {
      const connection = await this.api.pendingConnection(id);
      this.connection.set(connection);
      this.expired.set(false);
      if (connection.folder) this.folderName.set(connection.folder.name);
      this.runner.reset(connection.lastTest);
      this.tested.set(connection.lastTest);
    } catch {
      this.expired.set(true);
      this.pendingId.set(null);
    }
  }
}
