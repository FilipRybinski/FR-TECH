import { Component, inject } from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { injectDispatch } from '@ngrx/signals/events';
import { PreferencesSync } from '@fr-tech/auth/data-access';
import {
  preferencesEvents,
  PreferencesStore,
  SnackbarStore,
} from '@fr-tech/shared/state';
import type {
  Language,
  TextScale,
  ThemePreference,
} from '@fr-tech/shared/util-models';

import type { DashboardKey } from '../dashboard-keys';

interface ThemeOption {
  value: ThemePreference;
  label: DashboardKey;
  description: DashboardKey;
  /** Scope of the preview tile: it shows that theme's own tokens. */
  previewClass: string;
}

interface LanguageOption {
  value: Language;
  code: string;
  label: DashboardKey;
  native: DashboardKey;
}

const THEMES: readonly ThemeOption[] = [
  {
    value: 'light',
    label: 'dashboard.preferences.theme.light',
    description: 'dashboard.preferences.theme.lightHint',
    previewClass: 'theme-light',
  },
  {
    value: 'dark',
    label: 'dashboard.preferences.theme.dark',
    description: 'dashboard.preferences.theme.darkHint',
    previewClass: 'dark',
  },
  {
    value: 'system',
    label: 'dashboard.preferences.theme.system',
    description: 'dashboard.preferences.theme.systemHint',
    previewClass: '',
  },
];

interface TextScaleOption {
  value: TextScale;
  label: DashboardKey;
  description: DashboardKey;
  /** Size of the "Aa" sample (fixed: it must not grow with the choice). */
  samplePx: number;
}

const TEXT_SCALES: readonly TextScaleOption[] = [
  {
    value: 'sm',
    label: 'dashboard.preferences.textScale.sm',
    description: 'dashboard.preferences.textScale.smHint',
    samplePx: 20,
  },
  {
    value: 'md',
    label: 'dashboard.preferences.textScale.md',
    description: 'dashboard.preferences.textScale.mdHint',
    samplePx: 23,
  },
  {
    value: 'lg',
    label: 'dashboard.preferences.textScale.lg',
    description: 'dashboard.preferences.textScale.lgHint',
    samplePx: 26,
  },
  {
    value: 'xl',
    label: 'dashboard.preferences.textScale.xl',
    description: 'dashboard.preferences.textScale.xlHint',
    samplePx: 29,
  },
];

const LANGUAGES: readonly LanguageOption[] = [
  {
    value: 'pl',
    code: 'PL',
    label: 'dashboard.preferences.language.pl',
    native: 'dashboard.preferences.language.plNative',
  },
  {
    value: 'en',
    code: 'EN',
    label: 'dashboard.preferences.language.en',
    native: 'dashboard.preferences.language.enNative',
  },
];

/**
 * /app/preferences (SPEC § 4.9): theme, text size (D-U9), language, e-mail
 * notifications.
 * Every change applies at once and is saved by PreferencesSync; a saved
 * change is confirmed with "Zapisano zmiany", a failed one is rolled back
 * (with its own snackbar).
 */
@Component({
  selector: 'app-preferences-page',
  imports: [TranslocoDirective],
  templateUrl: './preferences-page.html',
  host: { class: 'mx-auto flex w-full max-w-[880px] flex-col gap-5' },
})
export class PreferencesPage {
  protected readonly preferences = inject(PreferencesStore);
  private readonly dispatch = injectDispatch(preferencesEvents);
  private readonly sync = inject(PreferencesSync);
  private readonly snackbar = inject(SnackbarStore);
  private readonly transloco = inject(TranslocoService);

  protected readonly themes = THEMES;
  protected readonly languages = LANGUAGES;
  protected readonly textScales = TEXT_SCALES;

  protected selectTheme(theme: ThemePreference): void {
    if (theme === this.preferences.theme()) return;
    this.dispatch.themeSelected(theme);
    void this.confirmSaved();
  }

  protected selectLanguage(language: Language): void {
    if (language === this.preferences.language()) return;
    this.dispatch.languageSelected(language);
    void this.confirmSaved();
  }

  protected selectTextScale(textScale: TextScale): void {
    if (textScale === this.preferences.textScale()) return;
    this.dispatch.textScaleSelected(textScale);
    void this.confirmSaved();
  }

  protected toggleEmail(): void {
    this.dispatch.emailNotificationsChanged(
      !this.preferences.emailNotifications(),
    );
    void this.confirmSaved();
  }

  /** Arrow keys move the choice inside a radio group (WAI-ARIA radio pattern). */
  protected onRadioKeydown<T>(
    event: KeyboardEvent,
    values: readonly T[],
    current: T,
    select: (value: T) => void,
  ): void {
    const step =
      event.key === 'ArrowRight' || event.key === 'ArrowDown'
        ? 1
        : event.key === 'ArrowLeft' || event.key === 'ArrowUp'
          ? -1
          : 0;
    if (step === 0) return;
    event.preventDefault();
    const index = values.indexOf(current);
    const next = (index + step + values.length) % values.length;
    select(values[next]);
    const group =
      event.target instanceof HTMLElement
        ? event.target.closest('[role="radiogroup"]')
        : null;
    group?.querySelectorAll<HTMLElement>('[role="radio"]')[next]?.focus();
  }

  protected readonly themeValues = THEMES.map((option) => option.value);
  protected readonly languageValues = LANGUAGES.map((option) => option.value);
  protected readonly textScaleValues = TEXT_SCALES.map(
    (option) => option.value,
  );
  protected readonly selectTextScaleFn = (value: TextScale) =>
    this.selectTextScale(value);
  protected readonly selectThemeFn = (value: ThemePreference) =>
    this.selectTheme(value);
  protected readonly selectLanguageFn = (value: Language) =>
    this.selectLanguage(value);

  private async confirmSaved(): Promise<void> {
    if (!(await this.sync.settled())) return;
    this.snackbar.success(
      this.transloco.translate('preferencesSave.saved.title'),
      this.transloco.translate('preferencesSave.saved.text'),
    );
  }
}
