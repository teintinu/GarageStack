/** The four states the PWA home page shows the car in. */
export type HomeMode = 'parked' | 'plugged' | 'driving' | 'charging'

export interface HomeModeStatus {
  isCharging: boolean | null
  engineRunning: boolean | null
  speed: number | null
  chargerConnected: boolean | null
}

export interface ChargingPowerStatus {
  obcPowerSinglePhase: number | null
  obcPowerThreePhase: number | null
  hvPower: number | null
}

/**
 * What the car is doing now. Charging wins over driving, so a car that reports both while it is
 * switched on at a charger still lands on the charging screen. Plugged in without charging is its
 * own state, so it does not look like a car just parked.
 */
export function homeMode(status: HomeModeStatus): HomeMode {
  if (status.isCharging === true) return 'charging'
  if (status.engineRunning === true || (status.speed ?? 0) > 5) return 'driving'
  if (status.chargerConnected === true) return 'plugged'
  return 'parked'
}

/**
 * The charging power in kW: the onboard charger's reading when there is one, otherwise the
 * high-voltage battery's power. Null when the car reports neither.
 */
export function chargingPowerKw(status: ChargingPowerStatus): number | null {
  const onboard = Math.max(status.obcPowerThreePhase ?? 0, status.obcPowerSinglePhase ?? 0)
  if (onboard > 0.05) return onboard
  const hv = Math.abs(status.hvPower ?? 0)
  return hv > 0.05 ? hv : null
}

/** Seconds until a stored deadline, at least zero, or null without a deadline. */
export function secondsLeft(deadlineAt: string | null, now: number): number | null {
  if (!deadlineAt) return null
  const deadline = Date.parse(deadlineAt)
  if (Number.isNaN(deadline)) return null
  return Math.max(0, Math.ceil((deadline - now) / 1000))
}
