import { booleanAttribute, Component, computed, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { ZardSkeletonComponent } from '@zard/components/skeleton';

/*
 * Placeholders shown while server data loads, shaped like the content they
 * stand for, so the page keeps its layout and the data fades in on its place.
 * Each one is a polite status region: screen readers hear "Wczytywanie…"
 * once, the gray blocks themselves are hidden from them.
 */

/** Widths that make placeholder lines look like text of varying length. */
const LINE_WIDTHS = ['w-3/4', 'w-1/2', 'w-2/3', 'w-5/6', 'w-2/5'];

function range(count: number): number[] {
  return Array.from({ length: Math.max(0, count) }, (_, i) => i);
}

const statusHost = {
  role: 'status',
  'aria-live': 'polite',
  'aria-busy': 'true',
};

/**
 * Rows of a list: a title line, a shorter second line, optionally an avatar
 * circle before and a pill after (notifications, recent sends, history).
 */
@Component({
  selector: 'app-skeleton-list',
  imports: [TranslocoDirective, ZardSkeletonComponent],
  template: `
    <ng-container *transloco="let t">
      <span class="sr-only">{{ t('loading.label') }}</span>
    </ng-container>
    <ul
      class="m-0 flex list-none flex-col p-0"
      [class.divide-y]="divided()"
      [class.divide-border]="divided()"
      aria-hidden="true"
    >
      @for (i of items(); track i) {
        <li class="flex items-center gap-3" [class]="rowClass()">
          @if (avatar()) {
            <z-skeleton class="size-8 shrink-0 rounded-full" />
          }
          <div class="flex min-w-0 flex-1 flex-col gap-2">
            <div [class]="width(i)"><z-skeleton class="h-3.5" /></div>
            <div [class]="width(i + 2)" class="max-w-40">
              <z-skeleton class="h-3" />
            </div>
          </div>
          @if (trailing()) {
            <z-skeleton class="h-5 w-16 shrink-0 rounded-full" />
          }
        </li>
      }
    </ul>
  `,
  host: { ...statusHost, class: 'block' },
})
export class SkeletonList {
  readonly rows = input(3);
  readonly avatar = input(false, { transform: booleanAttribute });
  readonly trailing = input(false, { transform: booleanAttribute });
  /** Lines between rows, as in lists with `divide-y`. */
  readonly divided = input(true);
  /** Padding of a row, to match the real list. */
  readonly rowClass = input('py-3');

  protected readonly items = computed(() => range(this.rows()));
  protected width(i: number): string {
    return LINE_WIDTHS[i % LINE_WIDTHS.length];
  }
}

/** A table: a header line and `rows` rows of `columns` cells. */
@Component({
  selector: 'app-skeleton-table',
  imports: [TranslocoDirective, ZardSkeletonComponent],
  template: `
    <ng-container *transloco="let t">
      <span class="sr-only">{{ t('loading.label') }}</span>
    </ng-container>
    <div class="flex flex-col text-sm" aria-hidden="true">
      <div class="flex gap-4 border-b border-border py-2.5">
        @for (c of cols(); track c) {
          <div class="min-w-0 flex-1"><z-skeleton class="h-3 w-16" /></div>
        }
      </div>
      @for (r of items(); track r) {
        <div class="flex items-center gap-4 border-b border-border py-3.5">
          @for (c of cols(); track c) {
            <div class="min-w-0 flex-1">
              <div [class]="width(r + c)"><z-skeleton class="h-3.5" /></div>
              @if (c === 0) {
                <div class="mt-2 w-1/2"><z-skeleton class="h-3" /></div>
              }
            </div>
          }
        </div>
      }
    </div>
  `,
  host: { ...statusHost, class: 'block' },
})
export class SkeletonTable {
  readonly rows = input(5);
  readonly columns = input(4);

  protected readonly items = computed(() => range(this.rows()));
  protected readonly cols = computed(() => range(this.columns()));
  protected width(i: number): string {
    return LINE_WIDTHS[i % LINE_WIDTHS.length];
  }
}

/** A grid of cards with a picture on top (event lists). */
@Component({
  selector: 'app-skeleton-cards',
  imports: [TranslocoDirective, ZardSkeletonComponent],
  template: `
    <ng-container *transloco="let t">
      <span class="sr-only">{{ t('loading.label') }}</span>
    </ng-container>
    <div class="grid gap-4" [class]="gridClass()" aria-hidden="true">
      @for (i of items(); track i) {
        <div
          class="flex flex-col overflow-hidden rounded-[14px] border border-border bg-card shadow-card"
        >
          <z-skeleton class="h-[132px] rounded-none" />
          <div class="flex flex-col gap-3 p-4">
            <div [class]="width(i)"><z-skeleton class="h-4" /></div>
            <z-skeleton class="h-3 w-28" />
            <div class="flex gap-4">
              <z-skeleton class="h-3 w-16" />
              <z-skeleton class="h-3 w-16" />
            </div>
          </div>
        </div>
      }
    </div>
  `,
  host: { ...statusHost, class: 'block' },
})
export class SkeletonCards {
  readonly count = input(6);
  readonly gridClass = input(
    'grid-cols-[repeat(auto-fill,minmax(min(100%,320px),1fr))]',
  );

  protected readonly items = computed(() => range(this.count()));
  protected width(i: number): string {
    return LINE_WIDTHS[i % LINE_WIDTHS.length];
  }
}

/**
 * A whole detail or form page: breadcrumb, title and lead, then a main card
 * and (with `aside`) a narrower side column, as on event and user details.
 */
@Component({
  selector: 'app-skeleton-page',
  imports: [TranslocoDirective, ZardSkeletonComponent],
  template: `
    <ng-container *transloco="let t">
      <span class="sr-only">{{ t('loading.label') }}</span>
    </ng-container>
    <div class="flex flex-col gap-5" aria-hidden="true">
      <div class="flex flex-col gap-2.5">
        <z-skeleton class="h-3 w-40" />
        <z-skeleton class="h-8 w-72 max-w-full" />
        <z-skeleton class="h-3.5 w-56 max-w-full" />
      </div>
      <div
        class="grid items-start gap-5"
        [class.lg:grid-cols-[minmax(0,1fr)_380px]]="aside()"
      >
        <div class="flex flex-col gap-5">
          @for (block of [0, 1]; track block) {
            <div
              class="flex flex-col gap-3 rounded-[14px] border border-border bg-card p-5 shadow-card"
            >
              <z-skeleton class="h-5 w-40" />
              <z-skeleton class="h-3.5 w-5/6" />
              <z-skeleton class="h-3.5 w-2/3" />
              @if (block === 0) {
                <z-skeleton class="mt-1 h-28" />
              }
            </div>
          }
        </div>
        @if (aside()) {
          <div
            class="flex flex-col gap-3 rounded-[14px] border border-border bg-card p-5 shadow-card"
          >
            <z-skeleton class="h-5 w-32" />
            @for (i of [0, 1, 2, 3]; track i) {
              <div class="flex justify-between gap-4">
                <z-skeleton class="h-3.5 w-24" />
                <z-skeleton class="h-3.5 w-16" />
              </div>
            }
          </div>
        }
      </div>
    </div>
  `,
  host: { ...statusHost, class: 'block' },
})
export class SkeletonPage {
  readonly aside = input(true);
}
