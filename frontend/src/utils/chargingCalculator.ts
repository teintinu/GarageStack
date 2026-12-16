/** Inputs the PWA asks for on the charging screen, in the car's metric units and the user's currency. */
export interface ChargingInputs {
  activationFee: number
  pricePerKwh: number
  idlePricePerMinute: number
  graceMinutes: number
  targetSocPercent: number
  powerKw: number
  usableBatteryKwh?: number
}

export interface ChargingEstimate {
  energyNeededKwh: number
  timeMinutes: number
  energyCost: number
  totalCost: number
  idleCostPerMinute: number
}

export function estimateCharging(
  currentSocPercent: number,
  inputs: ChargingInputs,
): ChargingEstimate {
  const current = Math.min(Math.max(currentSocPercent, 0), 100)
  const target = Math.max(current, Math.min(inputs.targetSocPercent, 100))
  const energy = ((target - current) / 100) * Math.max(inputs.usableBatteryKwh ?? 53.9, 1)
  const power = Math.max(inputs.powerKw, 0.1)
  const energyCost = energy * Math.max(inputs.pricePerKwh, 0)
  return {
    energyNeededKwh: energy,
    timeMinutes: (energy / power) * 60,
    energyCost,
    totalCost: Math.max(inputs.activationFee, 0) + energyCost,
    idleCostPerMinute: Math.max(inputs.idlePricePerMinute, 0),
  }
}

/** "fast" above 11 kW, "slow" at or below it, as the MG4 manual does. */
export function chargerTypeForPower(powerKw: number): 'fast' | 'slow' {
  return powerKw > 11 ? 'fast' : 'slow'
}

export function defaultTargetSoc(chargerType: 'fast' | 'slow'): 80 | 100 {
  return chargerType === 'fast' ? 80 : 100
}
