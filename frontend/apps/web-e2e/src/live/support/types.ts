import { type Browser, type BrowserContext, type Page } from '@playwright/test';
import { type Lang, type Theme } from './env';

export type CellKind = 'L' | 'L-sieć' | 'L-czas' | 'L-poczta' | 'Z';

export interface ReachEnv {
  browser: Browser;
  context: BrowserContext;
  page: Page;
  lang: Lang;
}

export interface LiveState {
  id: string;
  title: string;
  kind: CellKind;
  /** The data of the state is single-use (link, request, counter): reached once, language and theme switch in place. */
  once?: boolean;
  /** Chained states share one browser session (same cookies, same page); the state with `endSession` closes it. */
  session?: string;
  endSession?: boolean;
  /** The state is a modal: after a language or theme switch (done with the modal closed) this brings it back. */
  reopen?: (env: ReachEnv) => Promise<void>;
  /** Mockup options (`S.ctx`, `S.tf`) that match the way the app state is reached. */
  mockup?: { ctx?: string; tf?: boolean };
  /** Leaves `env.page` showing the state. May replace nothing else: the harness owns the page and the context. */
  reach: (env: ReachEnv) => Promise<void>;
}

export interface CellRecord {
  state: string;
  title: string;
  kind: CellKind;
  theme: Theme;
  lang: Lang;
  width: number;
  status: 'zgodne' | 'poprawione' | 'do decyzji' | 'Z' | 'nieudane';
  checks?: unknown;
  heading?: { app: string; mockup: string };
  textSimilarity?: number;
  screenshot?: string;
  mockupScreenshot?: string;
  note?: string;
}
