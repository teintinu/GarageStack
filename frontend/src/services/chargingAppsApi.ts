import { request, requestJson, send } from '@/services/apiCore'

export interface ChargingApp {
  id: number
  name: string
  credit: number
  createdAt: string
  updatedAt: string
}

export interface ChargingAppRequest {
  name: string
  credit: number
}

export const chargingAppsApi = {
  list: (vin: string) => request<ChargingApp[]>(`/api/vehicles/${vin}/charging-apps`),
  create: (vin: string, body: ChargingAppRequest) =>
    requestJson<ChargingApp>(`/api/vehicles/${vin}/charging-apps`, 'POST', body),
  update: (vin: string, id: number, body: ChargingAppRequest) =>
    requestJson<ChargingApp>(`/api/vehicles/${vin}/charging-apps/${id}`, 'PUT', body),
  remove: (vin: string, id: number) => send(`/api/vehicles/${vin}/charging-apps/${id}`, 'DELETE'),
}
