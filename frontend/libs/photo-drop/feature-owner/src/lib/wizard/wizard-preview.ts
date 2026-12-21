import { Component, computed, effect, input, signal } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';

/** Live preview of the guest page next to the wizard form (mockup "podglad"). */
@Component({
  selector: 'app-wizard-preview',
  imports: [TranslocoDirective],
  template: `
    <ng-container *transloco="let t">
      <section
        class="flex flex-col gap-2.5"
        [attr.aria-label]="t('photoDrop.wizard.preview.sample')"
      >
        <p class="m-0 text-xs font-semibold text-muted-foreground uppercase">
          {{ t('photoDrop.wizard.preview.sample') }}
        </p>
        <div
          class="flex flex-col gap-2 overflow-hidden rounded-xl border border-border bg-background"
        >
          @if (coverUrl(); as src) {
            <img [src]="src" alt="" class="h-28 w-full object-cover" />
          } @else {
            <div aria-hidden="true" class="h-28 w-full bg-accent"></div>
          }
          <div class="flex flex-col gap-1.5 p-4 pt-2">
            @if (meta()) {
              <p class="m-0 text-xs text-muted-foreground">{{ meta() }}</p>
            }
            <p
              class="m-0 font-heading text-lg font-bold [overflow-wrap:anywhere]"
            >
              {{ name() || t('photoDrop.wizard.title') }}
            </p>
            @if (greeting()) {
              <p
                class="m-0 line-clamp-3 text-sm [overflow-wrap:anywhere] text-muted-foreground"
              >
                {{ greeting() }}
              </p>
            }
          </div>
        </div>
        <p class="m-0 text-xs text-muted-foreground">
          {{ t('photoDrop.wizard.preview.guests') }}
        </p>
      </section>
    </ng-container>
  `,
  host: { class: 'block' },
})
export class WizardPreview {
  readonly name = input('');
  readonly date = input('');
  readonly organizer = input('');
  readonly greeting = input('');
  readonly cover = input<File | null>(null);

  protected readonly coverUrl = signal<string | null>(null);
  protected readonly meta = computed(() =>
    [this.date(), this.organizer().trim()].filter(Boolean).join(' · '),
  );

  constructor() {
    effect((onCleanup) => {
      const file = this.cover();
      if (!file) {
        this.coverUrl.set(null);
        return;
      }
      const url = URL.createObjectURL(file);
      this.coverUrl.set(url);
      onCleanup(() => URL.revokeObjectURL(url));
    });
  }
}
