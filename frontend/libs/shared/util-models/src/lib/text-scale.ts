/**
 * Size of the UI text (docs/archive/ACCOUNT-SETTINGS.md D-U9): 90, 100, 112.5 and
 * 125 % of the root font size. Set as `data-text-scale` on <html>; the theme
 * maps it to `font-size`, and every text size in the app is in `rem`.
 */
export type TextScale = 'sm' | 'md' | 'lg' | 'xl';

const TEXT_SCALES: readonly TextScale[] = ['sm', 'md', 'lg', 'xl'];

export const DEFAULT_TEXT_SCALE: TextScale = 'md';

export function isTextScale(value: unknown): value is TextScale {
  return TEXT_SCALES.some((scale) => scale === value);
}
