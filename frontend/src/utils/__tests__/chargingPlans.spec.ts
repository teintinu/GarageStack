import { describe, expect, it } from 'vitest'
import type { ChargingPlan } from '@/services/chargingPlanApi'
import { newestFinishedCharges } from '@/utils/chargingPlans'

function plan(id: number, startedAt: string, endedAt: string | null): ChargingPlan {
  return {
    id,
    startedAt,
    chargingStartedAt: null,
    endedAt,
    startSocPercent: 0,
    targetSocPercent: 100,
    autoStop: false,
    chargerType: 'manual',
    startPowerKw: 0,
    activationFee: 0,
    pricePerKwh: 0,
    idlePricePerMinute: 0,
    idleGraceMinutes: 0,
    finalSocPercent: null,
    energyKwh: 10,
    totalCost: 0,
    targetReached: false,
    stopReason: 'manual',
    isManual: true,
    locationName: null,
    city: null,
    appName: null,
    latitude: null,
    longitude: null,
  }
}

describe('newestFinishedCharges', () => {
  it('keeps finished charges only and sorts the newest first', () => {
    const sorted = newestFinishedCharges([
      plan(1, '2026-08-06T10:00:00Z', '2026-08-06T11:00:00Z'),
      plan(2, '2026-08-12T10:00:00Z', '2026-08-12T11:00:00Z'),
      plan(3, '2026-08-09T10:00:00Z', null),
      plan(4, '2026-08-08T10:00:00Z', '2026-08-08T11:00:00Z'),
    ])
    expect(sorted.map((entry) => entry.id)).toEqual([2, 4, 1])
  })
})
