import type { DailyStat } from '@/services/vehicleApi'

/**
 * Estimated range at a constant speed from the MG4 Urban 54 kWh geometry, calibrated by the
 * car's own daily consumption. All energy values are kWh; distances are km.
 *
 * The drag and rolling power are computed at the speed in metres per second, then turned into
 * energy per kilometre at the speed in km/h (the earlier version divided by m/s and overstated
 * consumption 3.6 times). The drivetrain efficiency and the auxiliary load come after the wheels.
 */
export const RANGE_MODEL = {
  usableBatteryKwh: 53.9,
  dragCoefficient: 0.27,
  frontalAreaM2: 2.26,
  massKg: 1504 + 80,
  rollingResistance: 0.011,
  drivetrainEfficiency: 0.86,
  airDensity: 1.2,
  gravity: 9.81,
  speedsKmh: [70, 80, 90, 100, 110, 120],
} as const

export interface RangeEstimate {
  speedKmh: number
  consumptionKwhPer100Km: number
  rangeKm: number
  fullRangeKm: number
}

export interface RangeCalibration {
  factor: number
  averageKwhPer100Km: number | null
  days: number
}

export interface RangeStatus {
  climateOn: boolean | null
  exteriorTemperature: number | null
}

/** Auxiliary load in kW: electronics plus climate, a little more on a very hot day. */
export function auxPowerKw(status: RangeStatus): number {
  let power = 0.45
  if (status.climateOn === true) power += 0.5
  if ((status.exteriorTemperature ?? 0) > 30) power += 0.2
  return power
}

/** Consumption at a constant speed, in kWh/100 km, including drivetrain losses and auxiliaries. */
export function consumptionKwhPer100Km(speedKmh: number, auxKw: number, calibration = 1): number {
  const speed = Math.max(speedKmh, 0.1)
  const metresPerSecond = speed / 3.6
  const aeroWatts =
    0.5 *
    RANGE_MODEL.airDensity *
    RANGE_MODEL.dragCoefficient *
    RANGE_MODEL.frontalAreaM2 *
    metresPerSecond ** 3
  const rollingWatts =
    RANGE_MODEL.rollingResistance * RANGE_MODEL.massKg * RANGE_MODEL.gravity * metresPerSecond
  const batteryWatts =
    (aeroWatts + rollingWatts) / RANGE_MODEL.drivetrainEfficiency + Math.max(auxKw, 0) * 1000
  // kW divided by km/h is kWh/km, times 100 gives kWh/100 km.
  return (batteryWatts / 1000 / speed) * 100 * Math.min(Math.max(calibration, 0.2), 3)
}

export function rangeEstimates(
  socPercent: number,
  auxKw: number,
  calibration = 1,
): RangeEstimate[] {
  const usableRemaining =
    (RANGE_MODEL.usableBatteryKwh * Math.min(Math.max(socPercent, 0), 100)) / 100
  return RANGE_MODEL.speedsKmh.map((speedKmh) => {
    const consumption = consumptionKwhPer100Km(speedKmh, auxKw, calibration)
    return {
      speedKmh,
      consumptionKwhPer100Km: consumption,
      rangeKm: consumption > 0 ? (usableRemaining / consumption) * 100 : 0,
      fullRangeKm: consumption > 0 ? (RANGE_MODEL.usableBatteryKwh / consumption) * 100 : 0,
    }
  })
}

/**
 * The calibration factor from the car's daily energy and distance totals. It compares the real
 * mixed-use consumption with the model at 80 km/h, so a heavy right foot or a cold day moves the
 * whole table instead of only one speed. Fewer than two usable days leave the factor at 1.
 */
export function rangeCalibration(stats: DailyStat[], auxKw: number): RangeCalibration {
  let energy = 0
  let distance = 0
  let days = 0
  for (const day of stats) {
    if (
      day.distanceKm === null ||
      day.counterTotal === null ||
      day.distanceKm <= 5 ||
      day.counterTotal <= 0
    )
      continue
    energy += day.counterTotal
    distance += day.distanceKm
    days += 1
  }
  if (distance <= 0 || days < 2) return { factor: 1, averageKwhPer100Km: null, days }

  const average = (energy / distance) * 100
  const reference = consumptionKwhPer100Km(80, auxKw, 1)
  const factor = Math.min(Math.max(average / Math.max(reference, 0.1), 0.65), 1.7)
  return { factor, averageKwhPer100Km: average, days }
}
