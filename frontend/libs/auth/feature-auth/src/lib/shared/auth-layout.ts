import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideArrowLeft } from '@ng-icons/lucide';
import { AuthIllustration } from './auth-illustration';
import { AuthPanelArt, type PanelArt } from './auth-panel-art';
import { LanguageToggle, Logo, ThemeToggle } from '@fr-tech/shared/ui';
import { HeaderActions } from '@fr-tech/shared/ui-layout';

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
    AuthPanelArt,
  ],
  viewProviders: [provideIcons({ lucideArrowLeft })],
  templateUrl: './auth-layout.html',
  host: { class: 'block min-h-dvh bg-soft text-foreground' },
  styles: `
    /* Same blue gradient with a dot pattern in both themes (design V3). */
    /* Mockup M1 panel (.aside): its own gradient and dots, 24 px padding, 16 px gap. */
    .m1-panel {
      position: relative;
      isolation: isolate;
      min-height: 560px;
      background:
        radial-gradient(ellipse at 60% 65%, #387eff 0, transparent 58%),
        linear-gradient(145deg, #0b2056, #1745b7 60%, #113681);
    }
    .m1-panel::before {
      content: '';
      position: absolute;
      inset: 0;
      z-index: -1;
      background: radial-gradient(#bedbff55 1px, transparent 1px) center / 20px
        20px;
      mask-image: linear-gradient(transparent, #000 50%, transparent);
    }
    .m1-panel [data-testid='auth-panel-title'] {
      font:
        700 clamp(28px, 4cqi, 40px) / 1.1 'Segoe UI Variable Display',
        'Segoe UI',
        sans-serif;
      letter-spacing: -0.04em;
      text-wrap: balance;
    }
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
   * Mockup M1: `reset` (new password), `secondStep` ("Drugi etap zostaje"), `google`, `wait` ("Czas na reakcję"), `alarm`
   * ("To nie Ty?") and `done` ("Gotowe").
   */
  readonly intro = input<
    | 'login'
    | 'account'
    | 'sent'
    | 'link'
    | 'google'
    | 'secondStep'
    | 'done'
    | 'reset'
    | 'wait'
    | 'alarm'
  >('link');

  /**
   * The screens of mockup M1 (reset, second step, Google, wait, alarm, done) have its panel: the logo, one heading, a lead
   * and the illustration of the kind. The older screens keep their own panel (claim, accent, lead).
   */
  protected readonly art = computed<PanelArt | null>(() => {
    switch (this.intro()) {
      case 'reset':
        return 'key';
      case 'secondStep':
        return 'phone';
      case 'google':
        return 'link';
      case 'wait':
        return 'clock';
      case 'alarm':
      case 'done':
        return 'shield';
      default:
        return null;
    }
  });

  /** Words of the accent line; each stays whole, so "FR-TECH" never breaks at the hyphen. */
  protected words(text: string): string[] {
    return text.split(' ').filter(Boolean);
  }
}
