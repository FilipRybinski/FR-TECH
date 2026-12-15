import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideArrowLeft } from '@ng-icons/lucide';
import { LanguageToggle, Logo, ThemeToggle } from '@myapp/shared/ui';
import { HeaderActions } from '@myapp/shared/ui-layout';

/**
 * Layout of every auth screen (login, register, e-mail links): the brand
 * panel on the left (hidden below 640 px, one line of claim and one of text), a top bar (back link, language,
 * theme, bell) and the content in a centered card.
 */
@Component({
  selector: 'app-auth-layout',
  imports: [
    RouterLink,
    TranslocoDirective,
    NgIcon,
    Logo,
    LanguageToggle,
    ThemeToggle,
    HeaderActions,
  ],
  viewProviders: [provideIcons({ lucideArrowLeft })],
  templateUrl: './auth-layout.html',
  host: { class: 'flex min-h-dvh flex-wrap bg-background text-foreground' },
})
export class AuthLayout {
  protected readonly year: number = new Date().getFullYear();

  /** Text of the brand panel: the three ways to sign in, or the account in general. */
  readonly intro = input<'login' | 'account'>('account');
}
