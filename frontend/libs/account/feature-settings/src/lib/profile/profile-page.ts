import { DatePipe } from '@angular/common';
import { Component, computed, inject, linkedSignal } from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validateStandardSchema,
  type ValidationError,
} from '@angular/forms/signals';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMail } from '@ng-icons/lucide';
import {
  AccountApi,
  accountQueryKeys,
  accountQueryOptions,
  fieldErrorCodes,
} from '@myapp/account/data-access';
import { authQueryKeys } from '@myapp/auth/data-access';
import { SnackbarStore } from '@myapp/shared/state';
import { SkeletonPage } from '@myapp/shared/ui';
import { fieldErrorKey } from '@myapp/shared/util-i18n';
import { injectQuery, QueryClient } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import { SettingsActions } from '../actions/settings-actions';
import { isSettingsKey, type SettingsKey } from '../settings-keys';
import {
  type ProfileModel,
  profileSchema,
  profileServerErrorKey,
} from './profile-schema';

type ProfileField = keyof ProfileModel;

const FIELDS: readonly {
  name: ProfileField;
  label: SettingsKey;
  autocomplete: string;
}[] = [
  { name: 'name', label: 'settings.profile.name', autocomplete: 'given-name' },
  {
    name: 'surname',
    label: 'settings.profile.surname',
    autocomplete: 'family-name',
  },
];

/**
 * Settings → Profil (D-U2): first name and surname (form, saved with a
 * button), the e-mail address (read only until the e-mail change part).
 */
@Component({
  selector: 'app-profile-page',
  imports: [
    DatePipe,
    FormField,
    FormRoot,
    TranslocoDirective,
    NgIcon,
    SkeletonPage,
    ZardButtonComponent,
    ZardInputComponent,
  ],
  viewProviders: [provideIcons({ lucideMail })],
  templateUrl: './profile-page.html',
  host: { class: 'flex flex-col gap-5' },
})
export class ProfilePage {
  protected readonly actions = inject(SettingsActions);
  private readonly api = inject(AccountApi);
  private readonly queryClient = inject(QueryClient);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);

  protected readonly account = injectQuery(() => accountQueryOptions(this.api));
  protected readonly fields = FIELDS;

  /** The server values; the form starts from them and "Anuluj" goes back to them. */
  private readonly saved = computed<ProfileModel>(() => ({
    name: this.account.data()?.name ?? '',
    surname: this.account.data()?.surname ?? '',
  }));
  private readonly model = linkedSignal<ProfileModel>(() => this.saved());

  protected readonly form = form(
    this.model,
    (path) => validateStandardSchema(path, profileSchema),
    { submission: { action: () => this.save() } },
  );

  /** Nothing to save until a name differs from the saved one (after trimming). */
  protected readonly changed = computed(() => {
    const { name, surname } = this.model();
    const saved = this.saved();
    return name.trim() !== saved.name || surname.trim() !== saved.surname;
  });

  protected error(name: ProfileField): SettingsKey | null {
    return fieldErrorKey(
      this.form[name](),
      isSettingsKey,
      'settings.errors.generic',
    );
  }

  protected reset(): void {
    this.model.set(this.saved());
  }

  private async save(): Promise<ValidationError.WithOptionalFieldTree[]> {
    const { name, surname } = this.model();
    try {
      const user = await this.api.updateProfile({
        name: name.trim(),
        surname: surname.trim(),
      });
      // The name shows in the sidebar and the gear menu: update the session too.
      this.queryClient.setQueryData(authQueryKeys.session(), user);
      await this.queryClient.invalidateQueries({
        queryKey: accountQueryKeys.account(),
      });
      this.snackbar.success(
        this.transloco.translate('settings.profile.saved'),
        this.transloco.translate('settings.profile.savedText'),
      );
      return [];
    } catch (error) {
      const codes = fieldErrorCodes(error);
      return FIELDS.flatMap(({ name: field }) => {
        const code = codes[field];
        return code
          ? [
              {
                kind: 'server',
                fieldTree: this.form[field],
                message: profileServerErrorKey(field, code),
              },
            ]
          : [];
      });
    }
  }
}
