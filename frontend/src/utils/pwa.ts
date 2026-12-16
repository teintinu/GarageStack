/** Matches while the page runs as the installed app, in its own window rather than a browser tab. */
export const INSTALLED_APP_QUERY = '(display-mode: standalone)'

/** Safari on iOS says so on the navigator instead, for an app added to the home screen. */
export function isIosHomeScreenApp(): boolean {
  return (
    typeof navigator !== 'undefined' &&
    'standalone' in navigator &&
    (navigator as Navigator & { standalone: boolean }).standalone === true
  )
}

/** Whether the page runs as the installed app right now. */
export function isInstalledApp(): boolean {
  return window.matchMedia?.(INSTALLED_APP_QUERY).matches === true || isIosHomeScreenApp()
}

/** iPhone and iPad, where install is the Safari share menu instead of a browser prompt. */
export function isIosDevice(): boolean {
  if (typeof navigator === 'undefined') return false
  return (
    /iPad|iPhone|iPod/.test(navigator.userAgent) ||
    (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1)
  )
}

/** Safari on a Mac, where install lives under File > Add to Dock instead of a prompt. */
export function isMacSafari(): boolean {
  if (typeof navigator === 'undefined') return false
  return (
    /Macintosh/.test(navigator.userAgent) &&
    /Safari/.test(navigator.userAgent) &&
    !/Chrome|Chromium|Edg|OPR|Firefox|FxiOS/.test(navigator.userAgent)
  )
}

/** Desktop Firefox, which does not install PWAs on a computer at all. */
export function isFirefoxDesktop(): boolean {
  if (typeof navigator === 'undefined') return false
  return (
    /Firefox/.test(navigator.userAgent) &&
    !/Android|iPhone|iPad|iPod|FxiOS/.test(navigator.userAgent)
  )
}
