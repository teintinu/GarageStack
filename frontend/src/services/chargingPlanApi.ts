import { buildQuery, request, requestJson } from '@/services/apiCore'

export type ChargingPlanChargerType = 'fast' | 'slow'
export type ChargingPlanEntryChargerType = ChargingPlanChargerType | 'manual'

export interface ChargingPlanRequest {
  targetSocPercent: number
  autoStop: boolean
  chargerType: ChargingPlanChargerType
  activationFee: number
  pricePerKwh: number
  idlePricePerMinute: number
  idleGraceMinutes: number
  startPowerKw: number
  startSocPercent?: number | null
}

/** One plan the server keeps for the car, active while `endedAt` is null. */
export interface ChargingPlan {
  id: number
  startedAt: string
  chargingStartedAt: string | null
  endedAt: string | null
  startSocPercent: number
  targetSocPercent: number
  autoStop: boolean
  chargerType: ChargingPlanEntryChargerType
  startPowerKw: number
  activationFee: number
  pricePerKwh: number
  idlePricePerMinute: number
  idleGraceMinutes: number
  finalSocPercent: number | null
  energyKwh: number | null
  appEnergyKwh: number | null
  totalCost: number | null
  targetReached: boolean
  stopReason: string | null
  isManual: boolean
  isPending: boolean
  isPrivate: boolean
  locationName: string | null
  city: string | null
  appName: string | null
  latitude: number | null
  longitude: number | null
  gpsLatitude: number | null
  gpsLongitude: number | null
}

export interface PendingChargingDetailsRequest {
  locationName?: string | null
  latitude?: number | null
  longitude?: number | null
  appName?: string | null
  isPrivate?: boolean | null
}

export interface ManualChargingRequest {
  performedAt: string
  energyKwh: number
  totalCost: number
  locationName?: string | null
  latitude?: number | null
  longitude?: number | null
  appName?: string | null
  appEnergyKwh?: number | null
  isPrivate?: boolean | null
}

export const chargingPlanApi = {
  list: (vin: string, limit = 20) =>
    request<ChargingPlan[]>(`/api/vehicles/${vin}/charging-plans${buildQuery({ limit })}`),
  /** Creates the active plan, or updates the one already open for this charge. */
  apply: (vin: string, plan: ChargingPlanRequest) =>
    requestJson<ChargingPlan>(`/api/vehicles/${vin}/charging-plans`, 'POST', plan),
  /** Ends the active plan and keeps its energy and cost totals as history. */
  finish: (vin: string, id: number) =>
    requestJson<ChargingPlan>(`/api/vehicles/${vin}/charging-plans/${id}/finish`, 'POST'),
  /** Records a past charge by hand, so old charges feed the history and cost per 100 km. */
  manual: (vin: string, body: ManualChargingRequest) =>
    requestJson<ChargingPlan>(`/api/vehicles/${vin}/charging-plans/manual`, 'POST', body),
  /** Fills in station and app while a pending charge is still running. */
  updatePendingDetails: (vin: string, id: number, body: PendingChargingDetailsRequest) =>
    requestJson<ChargingPlan>(`/api/vehicles/${vin}/charging-plans/${id}/details`, 'PUT', body),
  /** Edits a charge that was entered by hand, or completes a pending one. */
  updateManual: (vin: string, id: number, body: ManualChargingRequest) =>
    requestJson<ChargingPlan>(`/api/vehicles/${vin}/charging-plans/${id}`, 'PUT', body),
}
