import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideArrowLeft } from '@ng-icons/lucide';
import { AuthIllustration } from './auth-illustration';
import { LanguageToggle, Logo, ThemeToggle } from '@myapp/shared/ui';
import { HeaderActions } from '@myapp/shared/ui-layout';

/**
 * Layout of every auth screen (design V3): one rounded card on the soft page.
 * The brand panel (gradient, dots, illustration; hidden below 761 px) is on
 * the left, the form column with the logo on the right. Above the card sit
 * the back link, language, theme and bell; the copyright line is below it.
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
    AuthIllustration,
  ],
  viewProviders: [provideIcons({ lucideArrowLeft })],
  templateUrl: './auth-layout.html',
  host: { class: 'block min-h-dvh bg-soft text-foreground' },
  styles: `
    /* Same blue gradient with a dot pattern in both themes (design V3). */
    .auth-panel {
      background:
        radial-gradient(circle, #8db4ff33 1px, transparent 1.5px) 0 0 / 22px
          22px,
        linear-gradient(150deg, #102462, #194ac1 70%, #2866ed);
    }
  `,
})
export class AuthLayout {
  protected readonly year: number = new Date().getFullYear();

  /**
   * Text of the brand panel: the three ways to sign in (`login`), registration (`account`),
   * "Sprawdź skrzynkę" after the request (`sent`), or only the claim (`link`: e-mail link and other pages).
   * Connecting Google: `google`, `secondStep` ("Drugi etap zostaje") and `done` ("Gotowe").
   */
  readonly intro = input<
    'login' | 'account' | 'sent' | 'link' | 'google' | 'secondStep' | 'done'
  >('link');

  /** Words of the accent line; each stays whole, so "FR-TECH" never breaks at the hyphen. */
  protected words(text: string): string[] {
    return text.split(' ').filter(Boolean);
  }
}
