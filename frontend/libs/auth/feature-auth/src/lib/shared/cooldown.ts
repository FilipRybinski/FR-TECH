import {
  computed,
  DestroyRef,
  inject,
  signal,
  type Signal,
} from '@angular/core';

/** The backend sends a new link at most once a minute (SPEC § 4.7). */
const RESEND_COOLDOWN_SECONDS = 60;

export interface Cooldown {
  /** Seconds left; 0 when the action is available. */
  remaining: Signal<number>;
  active: Signal<boolean>;
  /** "0:57". */
  label: Signal<string>;
  /** "00:57" (minutes and seconds, always two digits). */
  clock: Signal<string>;
  /** Starts the countdown; `override` seconds instead of the default (e.g. Retry-After). */
  start(override?: number): void;
}

/** Countdown that blocks "wyślij ponownie" for a while. Call in an injection context. */
export function createCooldown(seconds = RESEND_COOLDOWN_SECONDS): Cooldown {
  const remaining = signal<number>(0);
  let timer: ReturnType<typeof setInterval> | undefined;
  const stop = () => {
    if (timer !== undefined) clearInterval(timer);
    timer = undefined;
  };
  inject(DestroyRef).onDestroy(stop);
  return {
    remaining,
    active: computed(() => remaining() > 0),
    label: computed(() => {
      const left = remaining();
      return `${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}`;
    }),
    clock: computed(() => {
      const left = remaining();
      return `${String(Math.floor(left / 60)).padStart(2, '0')}:${String(left % 60).padStart(2, '0')}`;
    }),
    start(override?: number) {
      stop();
      remaining.set(Math.max(1, Math.ceil(override ?? seconds)));
      timer = setInterval(() => {
        remaining.update((left) => Math.max(0, left - 1));
        if (remaining() === 0) stop();
      }, 1000);
    },
  };
}
