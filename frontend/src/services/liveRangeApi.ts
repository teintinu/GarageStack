import { request } from '@/services/apiCore'

/** The backend's rolling 15-minute range window. */
export interface LiveRange {
  available: boolean
  movingSeconds: number
  averageSpeedKmh: number | null
  averageConsumptionKwhPer100Km: number | null
  instantConsumptionKwhPer100Km: number | null
  aggressionKwhPer100Km: number | null
  socPercent: number | null
  currentSpeedKmh: number | null
  sampleCount: number
}

export const liveRangeApi = {
  get: (vin: string) => request<LiveRange>(`/api/vehicles/${vin}/range/live`),
}
