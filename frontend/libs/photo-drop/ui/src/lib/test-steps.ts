import { Component, input } from '@angular/core';

/** One row of the connection test (`TestStepDto` with translated title). */
export interface TestStepView {
  key: string;
  title: string;
  status: 'ok' | 'warn' | 'fail' | 'skipped' | 'running' | 'pending';
  message: string;
  durationMs: number | null;
}

const MARKS: Record<TestStepView['status'], string> = {
  ok: '✓',
  warn: '!',
  fail: '✕',
  skipped: '–',
  running: '…',
  pending: '·',
};

const TONES: Record<TestStepView['status'], string> = {
  ok: 'bg-success text-success-foreground',
  warn: 'bg-warning text-warning-foreground',
  fail: 'bg-destructive text-destructive-foreground',
  skipped: 'bg-muted text-muted-foreground',
  running: 'bg-accent text-brand animate-pulse motion-reduce:animate-none',
  pending: 'bg-muted text-muted-foreground',
};

/** The 7 steps of the connection test with ✓ / ! / ✕ / – and time (`EventCreate` step 2). */
@Component({
  selector: 'app-test-steps',
  template: `
    <ol
      class="m-0 flex list-none flex-col gap-2 p-0"
      [attr.aria-label]="label()"
    >
      @for (step of steps(); track step.key) {
        <li
          class="flex items-start gap-3 rounded-[10px] border border-border bg-card p-3"
          [attr.aria-current]="step.status === 'running' ? 'step' : null"
        >
          <span
            aria-hidden="true"
            class="flex size-6 flex-none items-center justify-center rounded-full text-xs font-bold"
            [class]="tone(step)"
            >{{ mark(step) }}</span
          >
          <span class="flex min-w-0 flex-1 flex-col gap-0.5">
            <span class="text-sm font-semibold">{{ step.title }}</span>
            @if (stateLabels()[step.status]; as state) {
              <span class="text-xs text-muted-foreground">{{ state }}</span>
            }
            @if (step.message) {
              <span
                class="text-[0.8125rem] leading-normal text-muted-foreground"
                >{{ step.message }}</span
              >
            }
          </span>
          @if (step.durationMs !== null) {
            <span class="flex-none text-xs text-muted-foreground tabular-nums"
              >{{ step.durationMs }} ms</span
            >
          }
        </li>
      }
    </ol>
  `,
})
export class TestSteps {
  readonly steps = input.required<readonly TestStepView[]>();
  readonly label = input.required<string>();
  /** Text of each state under the title ("Udana", "Błąd"...); none = marks only. */
  readonly stateLabels = input<Partial<Record<TestStepView['status'], string>>>(
    {},
  );

  protected mark(step: TestStepView): string {
    return MARKS[step.status];
  }

  protected tone(step: TestStepView): string {
    return TONES[step.status];
  }
}
