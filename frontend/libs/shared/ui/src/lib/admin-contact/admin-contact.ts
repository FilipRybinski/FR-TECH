import { Component, computed, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMail } from '@ng-icons/lucide';

/**
 * "Napisz do administratora" (mockups a8, a8u, c5n). With a configured address it is a mail link; without one
 * (`AdminContactConfiguration.Email` empty) the link is hidden and only `fallback` is shown. The address is never made up
 * here: it comes from the backend through the host, which also owns the texts (its own i18n scope).
 */
@Component({
  selector: 'app-admin-contact',
  imports: [NgIcon],
  viewProviders: [provideIcons({ lucideMail })],
  template: `
    @if (href(); as link) {
      <a
        data-testid="admin-contact-link"
        class="inline-flex min-h-[46px] items-center justify-center gap-2 self-center font-semibold text-brand underline-offset-4 hover:underline"
        [href]="link"
      >
        <ng-icon name="lucideMail" size="16" aria-hidden="true" />
        {{ label() }}
      </a>
    } @else {
      <p
        data-testid="admin-contact-note"
        class="m-0 text-center text-[0.8125rem] text-muted-foreground"
      >
        {{ fallback() }}
      </p>
    }
  `,
  host: { class: 'contents' },
})
export class AdminContact {
  /** The configured address, or null/empty while none is configured. */
  readonly email = input<string | null>(null);
  readonly label = input.required<string>();
  /** Shown instead of the link while no address is configured. */
  readonly fallback = input.required<string>();

  protected readonly href = computed(() => {
    const email = this.email()?.trim();
    return email ? `mailto:${email}` : null;
  });
}
