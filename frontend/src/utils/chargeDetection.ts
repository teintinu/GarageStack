import type { ChargingPlan } from '@/services/chargingPlanApi'
import type { ChargingStation } from '@/services/mapApi'
import { distanceKm, type LatLng } from '@/utils/geo'

/** The nearest charging station around a captured GPS position, or null when none is near enough. */
export function nearestChargingStation(
  stations: readonly ChargingStation[],
  latitude: number,
  longitude: number,
): ChargingStation | null {
  const from: LatLng = [latitude, longitude]
  let best: ChargingStation | null = null
  let bestKm = Number.POSITIVE_INFINITY
  for (const station of stations) {
    const km = distanceKm(from, [station.latitude, station.longitude])
    if (km < bestKm) {
      best = station
      bestKm = km
    }
  }
  return best
}

/** The closest place already used in history, used when the map has no station at the GPS point. */
export function nearestChargingLocation(
  plans: readonly ChargingPlan[],
  latitude: number,
  longitude: number,
  excludeId: number | null,
): { name: string; latitude: number; longitude: number } | null {
  const from: LatLng = [latitude, longitude]
  let best: { name: string; latitude: number; longitude: number } | null = null
  let bestKm = Number.POSITIVE_INFINITY
  for (const plan of plans) {
    if (plan.id === excludeId || plan.isPending) continue
    if (!plan.locationName?.trim() || plan.latitude === null || plan.longitude === null) continue
    const km = distanceKm(from, [plan.latitude, plan.longitude])
    if (km < bestKm) {
      best = { name: plan.locationName.trim(), latitude: plan.latitude, longitude: plan.longitude }
      bestKm = km
    }
  }
  return best
}

/** The app used on the last registered charge at this station, matched by name or nearby point. */
export function lastAppAtPlace(
  plans: readonly ChargingPlan[],
  name: string,
  latitude: number | null,
  longitude: number | null,
  excludeId: number | null,
): string | null {
  const wanted = name.trim().toLowerCase()
  const candidates = plans
    .filter((plan) => plan.id !== excludeId && !plan.isPending && plan.appName?.trim())
    .filter((plan) => {
      if (wanted && plan.locationName?.trim().toLowerCase() === wanted) return true
      if (latitude === null || longitude === null) return false
      if (plan.latitude === null || plan.longitude === null) return false
      return distanceKm([latitude, longitude], [plan.latitude, plan.longitude]) <= 0.3
    })
    .sort((a, b) => {
      const aTime = Date.parse(a.endedAt ?? a.startedAt)
      const bTime = Date.parse(b.endedAt ?? b.startedAt)
      return bTime - aTime
    })
  return candidates[0]?.appName?.trim() ?? null
}
