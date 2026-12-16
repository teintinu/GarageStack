import { buildQuery, request, requestJson } from '@/services/apiCore'

export type ChargingPlanChargerType = 'fast' | 'slow'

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
  chargerType: ChargingPlanChargerType
  startPowerKw: number
  activationFee: number
  pricePerKwh: number
  idlePricePerMinute: number
  idleGraceMinutes: number
  finalSocPercent: number | null
  energyKwh: number | null
  totalCost: number | null
  targetReached: boolean
  stopReason: string | null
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
}
