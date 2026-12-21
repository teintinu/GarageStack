import type { LiveRange } from '@/services/liveRangeApi'
import { consumptionKwhPer100Km } from '@/utils/rangeModel'

const RESERVE_PERCENT = 5
const USABLE_BATTERY_KWH = 53.9
const MAX_AGGRESSION_BOOST = 0.35
const AGGRESSION_REFERENCE = 40

export interface LiveRangeEstimates {
  instantRangeKm: number | null
  instantConsumptionKwhPer100Km: number | null
  averageRangeKm: number | null
  averageConsumptionKwhPer100Km: number | null
}

/**
 * Turns the backend's measured window into the two range figures. The measured consumption wins;
 * the physics model (calibrated by daily use) is the fallback, with the acceleration score raising
 * its consumption when the driver is accelerating hard. The reserve is left untouched at 5%.
 */
export function liveRangeEstimates(
  data: LiveRange,
  auxKw: number,
  calibrationFactor: number,
): LiveRangeEstimates {
  if (!data.available || data.socPercent === null || data.socPercent <= RESERVE_PERCENT) {
    return {
      instantRangeKm: null,
      instantConsumptionKwhPer100Km: null,
      averageRangeKm: null,
      averageConsumptionKwhPer100Km: null,
    }
  }

  const usableRemaining = (USABLE_BATTERY_KWH * (data.socPercent - RESERVE_PERCENT)) / 100
  const aggressionBoost = Math.min(
    Math.max((data.aggressionKwhPer100Km ?? 0) / AGGRESSION_REFERENCE, 0),
    MAX_AGGRESSION_BOOST,
  )
  const styleFactor = 1 + aggressionBoost
  const model = (speed: number) =>
    consumptionKwhPer100Km(Math.max(speed, 10), auxKw, calibrationFactor) * styleFactor

  const measuredAverage = data.averageConsumptionKwhPer100Km
  const averageConsumption =
    measuredAverage !== null && measuredAverage > 0
      ? measuredAverage
      : data.averageSpeedKmh !== null
        ? model(data.averageSpeedKmh)
        : null

  const measuredInstant = data.instantConsumptionKwhPer100Km
  const instantConsumption =
    measuredInstant !== null && measuredInstant > 0
      ? measuredInstant
      : data.currentSpeedKmh !== null && data.currentSpeedKmh >= 5
        ? model(data.currentSpeedKmh)
        : null

  return {
    instantRangeKm:
      instantConsumption !== null && instantConsumption > 0
        ? (usableRemaining / instantConsumption) * 100
        : null,
    instantConsumptionKwhPer100Km: instantConsumption,
    averageRangeKm:
      averageConsumption !== null && averageConsumption > 0
        ? (usableRemaining / averageConsumption) * 100
        : null,
    averageConsumptionKwhPer100Km: averageConsumption,
  }
}
