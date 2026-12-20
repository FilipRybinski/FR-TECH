import { Component, input } from '@angular/core';

/** The five line illustrations of the brand panel (mockup M1, `ill`): one per kind of screen. Decorative only. */
export type PanelArt = 'key' | 'phone' | 'link' | 'clock' | 'shield';

/**
 * Illustration of the M1 brand panel (viewBox 0 0 320 200, drop shadow, at most 200 px high). The colors are fixed like the
 * panel itself: it is blue in both themes.
 */
@Component({
  selector: 'app-auth-panel-art',
  host: { class: 'block' },
  template: `
    <svg
      viewBox="0 0 320 200"
      aria-hidden="true"
      focusable="false"
      class="block max-h-[200px] w-full drop-shadow-[0_16px_16px_#071a5540]"
    >
      @switch (kind()) {
        @case ('key') {
          <rect
            x="60"
            y="40"
            width="200"
            height="130"
            rx="20"
            fill="#ffffff22"
            stroke="#ffffff66"
            stroke-width="2"
          />
          <circle cx="160" cy="95" r="26" fill="#fff" />
          <path
            d="M160 80v18m-8-9h16"
            stroke="#1745b7"
            stroke-width="6"
            stroke-linecap="round"
          />
          <rect
            x="100"
            y="140"
            width="120"
            height="12"
            rx="6"
            fill="#ffffff55"
          />
          <circle cx="260" cy="40" r="10" fill="#9ccfff" />
        }
        @case ('phone') {
          <rect
            x="115"
            y="16"
            width="90"
            height="170"
            rx="18"
            fill="#ffffff22"
            stroke="#ffffff88"
            stroke-width="3"
          />
          <rect x="127" y="40" width="66" height="26" rx="8" fill="#fff" />
          <text
            x="160"
            y="59"
            font-size="16"
            font-family="Consolas,monospace"
            font-weight="700"
            fill="#1745b7"
            text-anchor="middle"
          >
            482 913
          </text>
          <rect x="127" y="78" width="66" height="8" rx="4" fill="#ffffff55" />
          <rect x="127" y="94" width="44" height="8" rx="4" fill="#ffffff44" />
          <path
            d="M60 100h30M230 100h30"
            stroke="#9ccfff"
            stroke-width="4"
            stroke-linecap="round"
          />
        }
        @case ('link') {
          <rect x="40" y="62" width="100" height="76" rx="18" fill="#fff" />
          <text
            x="90"
            y="108"
            font-size="30"
            font-weight="700"
            fill="#1745b7"
            text-anchor="middle"
            font-family="sans-serif"
          >
            FR
          </text>
          <rect
            x="180"
            y="62"
            width="100"
            height="76"
            rx="18"
            fill="#ffffff22"
            stroke="#ffffff88"
            stroke-width="3"
          />
          <circle cx="230" cy="100" r="22" fill="#fff" />
          <path
            d="M146 100h28"
            stroke="#9ccfff"
            stroke-width="6"
            stroke-linecap="round"
            stroke-dasharray="2 12"
          />
        }
        @case ('clock') {
          <circle
            cx="160"
            cy="100"
            r="64"
            fill="#ffffff22"
            stroke="#ffffff88"
            stroke-width="3"
          />
          <circle cx="160" cy="100" r="48" fill="#fff" />
          <path
            d="M160 70v32l20 14"
            fill="none"
            stroke="#1745b7"
            stroke-width="8"
            stroke-linecap="round"
            stroke-linejoin="round"
          />
          <circle cx="252" cy="52" r="10" fill="#9ccfff" />
        }
        @case ('shield') {
          <path
            d="M160 24l70 26v50c0 40-28 66-70 78-42-12-70-38-70-78V50z"
            fill="#ffffff22"
            stroke="#ffffff88"
            stroke-width="3"
          />
          <path
            d="M130 100l22 22 40-44"
            fill="none"
            stroke="#fff"
            stroke-width="10"
            stroke-linecap="round"
            stroke-linejoin="round"
          />
        }
      }
    </svg>
  `,
})
export class AuthPanelArt {
  readonly kind = input.required<PanelArt>();
}
