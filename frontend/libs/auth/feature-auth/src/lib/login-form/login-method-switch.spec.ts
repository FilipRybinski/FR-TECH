import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import { TestBed } from '@angular/core/testing';
import { provideI18nTesting } from '@fr-tech/shared/util-i18n/testing';

import authPl from '../../i18n/pl.json';
import { LoginMethodSwitch } from './login-method-switch';

/** Theme tokens of both themes, straight from the file the app is styled with. */
const TOKENS = readFileSync(
  resolve(
    import.meta.dirname,
    '../../../../../shared/theme/src/tokens/semantic.css',
  ),
  'utf8',
);

function themeBlock(selector: RegExp): string {
  const match = selector.exec(TOKENS);
  if (!match) throw new Error(`theme block ${selector} is missing`);
  // The block ends at the first closing brace on a line of its own.
  const rest = TOKENS.slice(match.index);
  return rest.slice(0, rest.indexOf('\n}'));
}

const token = (block: string, name: string): string => {
  const match = new RegExp(`--${name}:\\s*(#[0-9a-fA-F]{6})`).exec(block);
  if (!match) throw new Error(`--${name} is not a hex color`);
  return match[1];
};

function luminance(hex: string): number {
  const channels = [1, 3, 5].map((start) => {
    const value = parseInt(hex.slice(start, start + 2), 16) / 255;
    return value <= 0.03928 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
}

function contrast(foreground: string, background: string): number {
  const [light, dark] = [luminance(foreground), luminance(background)].sort(
    (a, b) => b - a,
  );
  return (light + 0.05) / (dark + 0.05);
}

describe('LoginMethodSwitch', () => {
  beforeEach(() =>
    TestBed.configureTestingModule({
      providers: [provideI18nTesting({ auth: authPl })],
    }),
  );

  async function render() {
    const fixture = TestBed.createComponent(LoginMethodSwitch);
    fixture.componentRef.setInput('method', 'code');
    fixture.componentRef.setInput('googleAvailable', true);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    return (id: string) =>
      el.querySelector<HTMLButtonElement>(`[data-testid="${id}"]`);
  }

  it('marks the chosen method with aria-pressed and a ring', async () => {
    const button = await render();
    expect(button('method-code')?.getAttribute('aria-pressed')).toBe('true');
    expect(button('method-password')?.getAttribute('aria-pressed')).toBe(
      'false',
    );
    expect(button('method-code')?.className).toContain('ring-brand');
  });

  it('writes the chosen label in the brand color on the card background', async () => {
    const chosen = (await render())('method-code');
    const classes = chosen?.className.split(/\s+/) ?? [];
    expect(classes).toContain('bg-card');
    expect(classes).toContain('text-brand');
  });

  it.each([
    ['light', /:root,\s*\.theme-light\s*\{/],
    ['dark', /^\.dark\s*\{/m],
  ])(
    'every state of the label reaches 4.5:1 in the %s theme',
    (_theme, selector) => {
      const block = themeBlock(selector);
      const pairs: [string, string][] = [
        ['brand', 'card'], // chosen
        ['muted-foreground', 'soft'], // other methods on the track
        ['accent-foreground', 'accent'], // other methods when hovered
      ];
      for (const [foreground, background] of pairs) {
        expect(
          contrast(token(block, foreground), token(block, background)),
          `${foreground} on ${background}`,
        ).toBeGreaterThanOrEqual(4.5);
      }
    },
  );

  it('documents why hover does not use the brand color: it is below 4.5:1 on the accent background in the light theme', () => {
    const light = themeBlock(/:root,\s*\.theme-light\s*\{/);
    expect(
      contrast(token(light, 'brand'), token(light, 'accent')),
    ).toBeLessThan(4.5);
  });
});
