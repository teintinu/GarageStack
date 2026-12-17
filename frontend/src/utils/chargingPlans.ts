import type { ChargingPlan } from '@/services/chargingPlanApi'

/** The time a recorded charge is ordered by: when it ended, or when it started if still open. */
export function chargingPlanTime(plan: ChargingPlan): number {
  return Date.parse(plan.endedAt ?? plan.startedAt)
}

/** Finished charges, newest first, for the history lists. */
export function newestFinishedCharges(plans: readonly ChargingPlan[]): ChargingPlan[] {
  return plans
    .filter((plan) => plan.endedAt !== null && !plan.isPending)
    .slice()
    .sort((a, b) => chargingPlanTime(b) - chargingPlanTime(a))
}

/** Auto-captured charges that have ended but still need station, app or cost filled in. */
export function newestPendingCharges(plans: readonly ChargingPlan[]): ChargingPlan[] {
  return plans
    .filter((plan) => plan.isPending && plan.endedAt !== null)
    .slice()
    .sort((a, b) => chargingPlanTime(b) - chargingPlanTime(a))
}
