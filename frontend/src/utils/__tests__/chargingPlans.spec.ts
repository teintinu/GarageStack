import { describe, expect, it } from 'vitest'
import type { ChargingPlan } from '@/services/chargingPlanApi'
import { newestFinishedCharges, newestPendingCharges } from '@/utils/chargingPlans'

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
    appEnergyKwh: null,
    totalCost: 0,
    targetReached: false,
    stopReason: 'manual',
    isManual: true,
    isPending: false,
    isPrivate: false,
    locationName: null,
    city: null,
    appName: null,
    latitude: null,
    longitude: null,
    gpsLatitude: null,
    gpsLongitude: null,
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

  it('keeps pending charges out of the history and lists ended pending ones separately', () => {
    const pending = plan(5, '2026-08-13T10:00:00Z', '2026-08-13T11:00:00Z')
    pending.isPending = true
    expect(
      newestFinishedCharges([plan(1, '2026-08-12T10:00:00Z', '2026-08-12T11:00:00Z'), pending]),
    ).toHaveLength(1)
    expect(newestPendingCharges([pending]).map((entry) => entry.id)).toEqual([5])
  })
})
