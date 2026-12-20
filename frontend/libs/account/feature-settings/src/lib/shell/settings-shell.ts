import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideShield, lucideUser, lucideUserX } from '@ng-icons/lucide';

import { SettingsActions } from '../actions/settings-actions';
import { ReauthDialog } from '../reauth/reauth-dialog';
import { ReauthFlow } from '../reauth/reauth-flow';
import { SettingsDialog } from '../actions/settings-dialog';
import type { SettingsKey } from '../settings-keys';

interface SettingsTab {
  path: string;
  label: SettingsKey;
  icon: string;
}

const TABS: readonly SettingsTab[] = [
  { path: 'profile', label: 'settings.tabs.profile', icon: 'lucideUser' },
  { path: 'security', label: 'settings.tabs.security', icon: 'lucideShield' },
  { path: 'account', label: 'settings.tabs.account', icon: 'lucideUserX' },
];

/**
 * Frame of `/app/settings` (docs/ARCHITECTURE.md § 3.2): header and
 * tabs as links (a tab = a route, so it can be bookmarked and the browser's
 * back button works); the tab content is the child route.
 */
@Component({
  selector: 'app-settings-shell',
  imports: [
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    ReauthDialog,
    SettingsDialog,
    TranslocoDirective,
    NgIcon,
  ],
  providers: [SettingsActions, ReauthFlow],
  viewProviders: [provideIcons({ lucideShield, lucideUser, lucideUserX })],
  templateUrl: './settings-shell.html',
  host: { class: 'mx-auto flex w-full max-w-[880px] flex-col gap-5' },
})
export class SettingsShell {
  protected readonly actions = inject(SettingsActions);
  protected readonly tabs = TABS;
}
