<template>
  <!-- Porter, drawn flat: for small sizes, quiet pages, and wherever the 3D one can't be shown -->
  <svg viewBox="0 0 64 64" fill="none" aria-hidden="true" class="porter-mark">
    <g stroke="var(--porter-ear, #a8d42a)" stroke-width="4" stroke-linecap="round" stroke-linejoin="round">
      <path d="M10.5 24.5C7.5 25 8.3 28 8.3 31.500S7 36 4 37c3 1 4.3 2 4.3 5.500s-.8 6.5 2.2 7" />
      <path d="M53.5 24.500c3 .5 2.2 3.5 2.2 7S57 36 60 37c-3 1-4.3 2-4.3 5.500s.8 6.5-2.2 7" />
    </g>
    <rect x="12" y="19" width="40" height="37" rx="15" fill="#eef5ea" />
    <rect x="16.5" y="25.5" width="31" height="24.5" rx="10.5" fill="#07150f" />
    <g class="porter-eyes" fill="#d2ff4f"><rect x="23" y="31" width="4.2" height="8.4" rx="2.1" /><rect x="36.8" y="31" width="4.2" height="8.4" rx="2.1" /></g>
    <path d="M28.5 43.300c1.9 2 5.1 2 7 0" stroke="#d2ff4f" stroke-width="2" stroke-linecap="round" />
    <g transform="translate(-6.5 .8) rotate(6 36 14) translate(-3.2 0) scale(1.12 1)">
      <path d="M24.5 8.500c0-2 1.5-3.2 3.5-3.200h15c2 0 3.5 1.2 3.5 3.200l-1 9h-20z" fill="var(--porter-cap, #1b5a41)" />
      <rect x="24" y="15.5" width="23" height="4.8" rx="2.4" fill="#d2ff4f" /><circle cx="35.5" cy="4.3" r="2.5" fill="#d2ff4f" />
    </g>
  </svg>
</template>
