import { Component, ElementRef, inject, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { type AppModuleDef } from '@fr-tech/dashboard/data-access-layout';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCamera, lucideShieldCheck } from '@ng-icons/lucide';
import { ZardButtonComponent } from '@zard/components/button';

/** A press on a catalog row; the page hands it to the grid, which starts the drag. */
export interface PanelPress {
  module: string;
  event: PointerEvent;
}

/**
 * The "Kafelki" panel of the dashboard in edit mode (design "pulpit", D4): an
 * `<aside>` beside the grid (page at least 800 px wide) or below it. Every row
 * has a handle to drag from and a "+" button (add without dragging, WCAG 2.5.7).
 * It is no dialog: no focus trap, the grid stays reachable.
 */
@Component({
  selector: 'app-tile-panel',
  imports: [TranslocoDirective, ZardButtonComponent, NgIcon],
  viewProviders: [provideIcons({ lucideCamera, lucideShieldCheck })],
  host: { class: 'block min-w-0' },
  styles: `
    @media (prefers-reduced-motion: no-preference) {
      @keyframes drawer-enter {
        from {
          clip-path: inset(0 0 0 100%);
          opacity: 0.7;
        }
        to {
          clip-path: inset(0);
          opacity: 1;
        }
      }
      @keyframes drawer-enter-below {
        from {
          clip-path: inset(0 0 100%);
          opacity: 0.7;
        }
        to {
          clip-path: inset(0);
          opacity: 1;
        }
      }
      aside {
        animation: drawer-enter 240ms cubic-bezier(0.2, 0.8, 0.2, 1) both;
      }
      aside[data-beside='false'] {
        animation-name: drawer-enter-below;
      }
      .row {
        transition:
          background-color 140ms ease,
          border-color 140ms ease;
      }
    }
    .row:has(.grab:not(:disabled)):is(:hover, :focus-within) {
      background: var(--accent);
      border-color: var(--brand);
    }
    .row:has(.grab:not(:disabled)):is(:hover, :focus-within) :is(.icon, .plus) {
      background: var(--card);
    }
    .grab:not(:disabled) {
      cursor: grab;
    }
    .grab:not(:disabled):active {
      cursor: grabbing;
    }
    .plus:disabled {
      background: transparent;
      border-color: transparent;
      color: var(--muted-foreground);
      opacity: 1;
    }
    @media (max-width: 639px) {
      .desc {
        display: none;
      }
      .grab {
        min-height: 49px;
      }
    }
    @media (forced-colors: active) {
      .row,
      .plus {
        border: 1px solid CanvasText;
      }
    }
  `,
  template: `
    <aside
      *transloco="let t"
      class="grid gap-3.5 border-border bg-card px-[clamp(12px,1.8vw,24px)] py-5 max-[799px]:gap-2 max-[799px]:border-t max-[799px]:py-3 min-[800px]:border-s"
      [class.sticky]="beside()"
      [class.top-0]="beside()"
      [attr.data-beside]="beside()"
      aria-labelledby="tile-panel-title"
      data-testid="tile-panel"
    >
      <div class="flex items-center justify-between gap-2">
        <h2
          id="tile-panel-title"
          class="m-0 font-heading text-lg leading-none font-semibold tracking-tight"
        >
          {{ t('home.panel.title') }}
        </h2>
        <button
          z-button
          zType="ghost"
          type="button"
          class="size-11 p-0 text-lg"
          data-testid="panel-close"
          [attr.aria-label]="t('home.panel.close')"
          (click)="closed.emit()"
        >
          <span aria-hidden="true">×</span>
        </button>
      </div>
      <p class="m-0 text-[13px] text-muted-foreground">
        {{ t('home.panel.lead') }}
      </p>
      <div
        class="grid gap-[9px] max-[799px]:grid-cols-[repeat(auto-fit,minmax(min(100%,210px),1fr))] max-[639px]:gap-1.5"
      >
        @for (m of modules(); track m.key) {
          @let name = t(m.label);
          @let added = pinned().has(m.key);
          <div
            class="row relative grid grid-cols-[minmax(0,1fr)_auto] items-center gap-[5px] rounded-xl border border-border bg-background p-[5px]"
          >
            <button
              type="button"
              class="grab grid min-h-[59px] w-full touch-none grid-cols-[auto_minmax(0,1fr)] items-center gap-2 rounded-[7px] border-0 bg-transparent p-1.5 text-start text-inherit outline-none select-none focus-visible:outline-2 focus-visible:outline-offset-[3px] focus-visible:outline-brand"
              [disabled]="added"
              [attr.data-module]="m.key"
              [attr.aria-label]="
                (added
                  ? t('home.panel.onDashboard', { name })
                  : t('home.panel.dragOrAdd', { name })) +
                '. ' +
                t(m.description)
              "
              (pointerdown)="
                !added && pressed.emit({ module: m.key, event: $event })
              "
              (click)="added || add.emit(m.key)"
            >
              <span
                class="icon grid size-[34px] place-items-center rounded-[9px] bg-accent text-brand"
                aria-hidden="true"
              >
                <ng-icon [name]="m.icon" size="20" />
              </span>
              <span class="min-w-0">
                <strong class="block [overflow-wrap:anywhere]">{{
                  name
                }}</strong>
                <small
                  class="desc block text-[11px] [overflow-wrap:anywhere] text-muted-foreground"
                  >{{ t(m.description) }}</small
                >
              </span>
            </button>
            <button
              type="button"
              class="plus inline-flex size-11 items-center justify-center rounded-[9px] border border-[color-mix(in_srgb,var(--border),var(--muted-foreground)_45%)] bg-secondary p-0 text-[21px] leading-none font-semibold outline-none hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-[3px] focus-visible:outline-brand"
              [disabled]="added"
              [attr.data-add]="m.key"
              [attr.aria-label]="
                added
                  ? t('home.panel.onDashboard', { name })
                  : t('home.panel.add', { name })
              "
              (click)="add.emit(m.key)"
            >
              <span aria-hidden="true">{{ added ? '✓' : '+' }}</span>
            </button>
          </div>
        }
      </div>
      <details class="border-t border-border">
        <summary
          class="min-h-11 cursor-pointer px-px py-[11px] text-brand outline-none focus-visible:outline-2 focus-visible:outline-offset-[3px] focus-visible:outline-brand"
        >
          {{ t('home.panel.keyboard') }}
        </summary>
        <p class="m-0 text-[13px] text-muted-foreground">
          {{ t('home.panel.keyboardText') }}
        </p>
      </details>
    </aside>
  `,
})
export class TilePanel {
  readonly modules = input.required<readonly AppModuleDef[]>();
  readonly pinned = input.required<ReadonlySet<string>>();
  /** Beside the grid (page at least 800 px wide) or below it. */
  readonly beside = input(true);

  readonly closed = output<void>();
  /** "+" or a click on the row: add at the first free place. */
  readonly add = output<string>();
  readonly pressed = output<PanelPress>();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Brings the panel into view (it stands below the grid on a narrow page). */
  scrollIntoView(): void {
    const element = this.host.nativeElement;
    if (typeof element.scrollIntoView !== 'function') return;
    const calm =
      typeof matchMedia === 'function' &&
      matchMedia('(prefers-reduced-motion: reduce)').matches;
    element.scrollIntoView({
      block: 'nearest',
      behavior: calm ? 'auto' : 'smooth',
    });
  }

  focusClose(): void {
    this.host.nativeElement
      .querySelector<HTMLElement>('[data-testid="panel-close"]')
      ?.focus({ preventScroll: true });
  }

  /** Focus the "+" of a module; false when it is not enabled (already added). */
  focusAdd(module: string): boolean {
    const button = this.host.nativeElement.querySelector<HTMLButtonElement>(
      `button[data-add="${module}"]`,
    );
    if (!button || button.disabled) return false;
    button.focus({ preventScroll: true });
    return true;
  }
}
