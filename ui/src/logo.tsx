/** Only the waves follow the accent color; the letter and tile stay, so the logo remains recognizable. */
export const Logo = () => (
  <svg className="logo" viewBox="0 0 64 64" aria-hidden="true">
    <rect className="logo-tile" width="64" height="64" rx="16" />
    <path className="logo-wave logo-echo" d="M41.5 12.5l12 10-8 9.5 8 9.5-12 10" />
    <path className="logo-wave" d="M29.5 12.5l12 10-8 9.5 8 9.5-12 10" />
    <path className="logo-letter" d="M13 13v38M13 13l16 9.5L13 32l16 9.5L13 51" />
  </svg>
)
