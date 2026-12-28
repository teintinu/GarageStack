import type { ChargingPlan } from '@/services/chargingPlanApi'

export type ChargePriceLevel = 'low' | 'mid' | 'high'

export interface ChargeLocation {
  key: string
  name: string
  latitude: number
  longitude: number
  count: number
  averagePrice: number | null
  level: ChargePriceLevel
}

export type ChargeLocationPlan = Pick<
  ChargingPlan,
  'locationName' | 'latitude' | 'longitude' | 'totalCost' | 'energyKwh'
> & { gpsLatitude?: number | null; gpsLongitude?: number | null }

function median(values: readonly number[]): number {
  const sorted = [...values].sort((a, b) => a - b)
  const middle = Math.floor(sorted.length / 2)
  return sorted.length % 2 === 0 ? (sorted[middle - 1]! + sorted[middle]!) / 2 : sorted[middle]!
}

/**
 * Groups charges into physical places, counts them and gives each place a price level relative
 * to the median: below median minus one standard deviation is low, above median plus one is high,
 * and everything in between is mid. Places without a usable energy/cost pair stay mid.
 */
export function chargeLocations(plans: readonly ChargeLocationPlan[]): ChargeLocation[] {
  const groups = new Map<
    string,
    {
      name: string
      latitude: number
      longitude: number
      count: number
      cost: number
      energy: number
    }
  >()

  for (const plan of plans) {
    const latitude = plan.gpsLatitude ?? plan.latitude
    const longitude = plan.gpsLongitude ?? plan.longitude
    if (latitude === null || longitude === null) continue
    if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) continue
    const name = plan.locationName?.trim() ?? ''
    const key = name
      ? `name:${name.toLowerCase()}`
      : `coord:${latitude.toFixed(4)},${longitude.toFixed(4)}`
    const group = groups.get(key) ?? {
      name,
      latitude: 0,
      longitude: 0,
      count: 0,
      cost: 0,
      energy: 0,
    }
    group.latitude += latitude
    group.longitude += longitude
    group.count += 1
    const energy = plan.energyKwh ?? 0
    if (plan.totalCost !== null && plan.totalCost > 0 && energy > 0.001) {
      group.cost += plan.totalCost
      group.energy += energy
    }
    groups.set(key, group)
  }

  const locations = [...groups.entries()].map(([key, group]) => ({
    key,
    name: group.name,
    latitude: group.latitude / group.count,
    longitude: group.longitude / group.count,
    count: group.count,
    averagePrice: group.energy > 0 ? group.cost / group.energy : null,
  }))

  const prices = locations
    .map((location) => location.averagePrice)
    .filter((price): price is number => price !== null)
  const middlePrice = prices.length > 0 ? median(prices) : 0
  const mean = prices.length > 0 ? prices.reduce((sum, price) => sum + price, 0) / prices.length : 0
  const standardDeviation =
    prices.length > 0
      ? Math.sqrt(prices.reduce((sum, price) => sum + (price - mean) ** 2, 0) / prices.length)
      : 0

  return locations
    .map((location): ChargeLocation => {
      let level: ChargePriceLevel = 'mid'
      if (location.averagePrice !== null && prices.length > 1 && standardDeviation > 0) {
        if (location.averagePrice < middlePrice - standardDeviation) level = 'low'
        else if (location.averagePrice > middlePrice + standardDeviation) level = 'high'
      }
      return { ...location, level }
    })
    .sort((a, b) => b.count - a.count || a.name.localeCompare(b.name))
}

export interface ChargePriceThresholds {
  low: number
  high: number
}

/**
 * The two price thresholds behind the marker levels, so the map legend can show R$ values
 * instead of standard-deviation wording. Null when fewer than two priced places or no spread.
 */
export function chargePriceThresholds(
  plans: readonly ChargeLocationPlan[],
): ChargePriceThresholds | null {
  const prices = chargeLocations(plans)
    .map((location) => location.averagePrice)
    .filter((price): price is number => price !== null)
  if (prices.length <= 1) return null
  const middle = median(prices)
  const mean = prices.reduce((sum, price) => sum + price, 0) / prices.length
  const standardDeviation = Math.sqrt(
    prices.reduce((sum, price) => sum + (price - mean) ** 2, 0) / prices.length,
  )
  if (standardDeviation <= 0) return null
  return {
    low: Math.max(0, middle - standardDeviation),
    high: middle + standardDeviation,
  }
}
