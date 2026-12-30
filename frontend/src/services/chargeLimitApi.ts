import { requestJson, request } from '@/services/apiCore'

/** The per-car charging limit, saved on the server for every browser and enforced without one. */
export interface ChargeLimit {
  /** Stop at this state of charge, 50 to 100. */
  targetSocPercent: number
  /** Stop the charge at the target; always false at 100%. */
  autoStop: boolean
}

const url = (vin: string) => `/api/vehicles/${vin}/charge-limit`

export const chargeLimitApi = {
  get: (vin: string) => request<ChargeLimit>(url(vin)),
  save: (vin: string, limit: ChargeLimit) => requestJson<ChargeLimit>(url(vin), 'PUT', limit),
}
