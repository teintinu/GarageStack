import { request, send } from '@/services/apiCore'

export type SafetyAlertKind = 'heating' | 'unlocked' | 'low-beam'

/** An open safety alert from the server-side monitor, same one the iPhone app reads. */
export interface SafetyAlert {
  id: string
  kind: SafetyAlertKind
  title: string
  message: string
  autoAction: boolean
  createdAt: string
  deadlineAt: string | null
  secondsLeft: number | null
}

export const safetyApi = {
  list: (vin: string) => request<SafetyAlert[]>(`/api/vehicles/${vin}/safety`),
  /** Drops the pending action, or dismisses a notice, until the condition clears. */
  cancel: (vin: string, alertId: string) =>
    send(`/api/vehicles/${vin}/safety/${encodeURIComponent(alertId)}/cancel`, 'POST'),
}
