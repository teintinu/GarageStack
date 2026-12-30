/** The server stops just before the next whole percent, so an 80% limit ends near 81%. */
export const AUTO_STOP_MARGIN_PERCENT = 0.9

/** The state of charge at which an automatic stop is sent for a selected target. */
export function autoStopSoc(targetSocPercent: number): number {
  return Math.min(100, targetSocPercent + AUTO_STOP_MARGIN_PERCENT)
}
