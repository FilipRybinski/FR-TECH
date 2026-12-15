import { Component } from '@angular/core';

/**
 * Illustration of the brand panel (design V3): an envelope with the code
 * tile, a card with the password dots and dashed orbits. Decorative only.
 * The colors are fixed: the panel is blue in both themes.
 */
@Component({
  selector: 'app-auth-illustration',
  host: { class: 'block' },
  template: `
    <svg
      viewBox="0 0 400 320"
      aria-hidden="true"
      focusable="false"
      class="mx-auto my-4 block w-full"
    >
      <defs>
        <linearGradient id="auth-envelope-front" x2="0.8" y2="1">
          <stop stop-color="#f6fbff" />
          <stop offset="1" stop-color="#87baff" />
        </linearGradient>
      </defs>
      <g fill="none" stroke="#a9cbff" opacity="0.55">
        <ellipse
          cx="200"
          cy="170"
          rx="195"
          ry="78"
          transform="rotate(-25 200 170)"
          stroke-dasharray="5 6"
        />
        <circle cx="200" cy="166" r="141" opacity="0.4" />
      </g>
      <g transform="rotate(-9 200 172)">
        <path fill="#102c85" d="M75 143L190 51Q200 43 210 51L325 143V268H75Z" />
        <g class="auth-letter">
          <rect x="101" y="58" width="198" height="155" rx="16" fill="white" />
          <g fill="#2557e0">
            <rect x="124" y="83" width="14" height="14" rx="4" />
            <rect x="142" y="83" width="14" height="14" rx="4" />
            <rect x="160" y="83" width="14" height="14" rx="4" />
            <rect x="124" y="101" width="14" height="14" rx="4" />
            <rect x="124" y="119" width="14" height="14" rx="4" />
          </g>
          <g fill="#80aaff">
            <rect x="142" y="101" width="14" height="14" rx="4" />
            <circle cx="167" cy="126" r="7" />
          </g>
          <path
            stroke="#d7e6ff"
            stroke-width="8"
            stroke-linecap="round"
            d="M196 93H277M196 111H247"
          />
        </g>
        <path
          fill="#78a8ff"
          d="M75 143L200 219 325 143V260Q325 280 305 280H95Q75 280 75 260Z"
        />
        <path
          fill="url(#auth-envelope-front)"
          d="M76 266L186 191Q200 181 214 191L324 266Q322 280 305 280H95Q80 280 76 266"
        />
      </g>
      <g transform="translate(176 144) rotate(7)">
        <rect
          width="192"
          height="62"
          rx="17"
          y="6"
          fill="#102462"
          opacity="0.22"
        />
        <rect width="192" height="62" rx="17" fill="white" />
        <path
          d="M29 31H163"
          stroke="#2557e0"
          stroke-width="13"
          stroke-linecap="round"
          stroke-dasharray="0 26"
        />
      </g>
      <path
        d="M50 54V92M31 73H69M335 62V84M324 73H346"
        stroke="white"
        stroke-width="5"
        stroke-linecap="round"
      />
      <circle cx="54" cy="247" r="9" fill="#8ecbff" />
    </svg>
  `,
  styles: `
    .auth-letter {
      animation: auth-letter-rise 0.55s ease-out;
    }
    @keyframes auth-letter-rise {
      from {
        transform: translateY(28px);
        opacity: 0.2;
      }
    }
    @media (prefers-reduced-motion: reduce) {
      .auth-letter {
        animation: none;
      }
    }
  `,
})
export class AuthIllustration {}
