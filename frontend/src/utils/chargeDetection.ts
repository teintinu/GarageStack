import type { ChargingPlan } from '@/services/chargingPlanApi'
import type { ChargingStation } from '@/services/mapApi'
import { distanceKm, type LatLng } from '@/utils/geo'

/** The nearest charging station around a captured GPS position, or null when none is near enough. */
export function nearestChargingStation(
  stations: readonly ChargingStation[],
  latitude: number,
  longitude: number,
  maxDistanceKm = 0.3,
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
  return bestKm <= maxDistanceKm ? best : null
}

/** The closest place already used in history, used when the map has no station at the GPS point. */
export function nearestChargingLocation(
  plans: readonly ChargingPlan[],
  latitude: number,
  longitude: number,
  excludeId: number | null,
  maxDistanceKm = 0.25,
): { name: string; latitude: number; longitude: number; isPrivate: boolean } | null {
  const from: LatLng = [latitude, longitude]
  let best: { name: string; latitude: number; longitude: number; isPrivate: boolean } | null = null
  let bestKm = Number.POSITIVE_INFINITY
  for (const plan of plans) {
    if (plan.id === excludeId || plan.isPending) continue
    const latitude = plan.gpsLatitude ?? plan.latitude
    const longitude = plan.gpsLongitude ?? plan.longitude
    if (!plan.locationName?.trim() || latitude === null || longitude === null) continue
    const km = distanceKm(from, [latitude, longitude])
    if (km < bestKm) {
      best = { name: plan.locationName.trim(), latitude, longitude, isPrivate: plan.isPrivate }
      bestKm = km
    }
  }
  return bestKm <= maxDistanceKm ? best : null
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
    .filter(
      (plan) => plan.id !== excludeId && !plan.isPending && !plan.isPrivate && plan.appName?.trim(),
    )
    .filter((plan) => {
      if (wanted && plan.locationName?.trim().toLowerCase() === wanted) return true
      if (latitude === null || longitude === null) return false
      const otherLatitude = plan.gpsLatitude ?? plan.latitude
      const otherLongitude = plan.gpsLongitude ?? plan.longitude
      if (otherLatitude === null || otherLongitude === null) return false
      return distanceKm([latitude, longitude], [otherLatitude, otherLongitude]) <= 0.3
    })
    .sort((a, b) => {
      const aTime = Date.parse(a.endedAt ?? a.startedAt)
      const bTime = Date.parse(b.endedAt ?? b.startedAt)
      return bTime - aTime
    })
  return candidates[0]?.appName?.trim() ?? null
}
