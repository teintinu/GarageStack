import { describe, expect, it } from 'vitest'
import type { LiveRange } from '@/services/liveRangeApi'
import { liveRangeEstimates } from '@/utils/liveRange'

const base: LiveRange = {
  available: true,
  movingSeconds: 300,
  averageSpeedKmh: 60,
  averageConsumptionKwhPer100Km: 20,
  instantConsumptionKwhPer100Km: 10,
  aggressionKwhPer100Km: 0,
  socPercent: 55,
  currentSpeedKmh: 60,
  sampleCount: 5,
}

describe('liveRangeEstimates', () => {
  it('uses measured consumption and leaves 5% reserve', () => {
    const result = liveRangeEstimates(base, 0.45, 1)
    const usable = 53.9 * 0.5
    expect(result.instantRangeKm).toBeCloseTo((usable / 10) * 100, 5)
    expect(result.averageRangeKm).toBeCloseTo((usable / 20) * 100, 5)
    expect(result.instantConsumptionKwhPer100Km).toBe(10)
    expect(result.averageConsumptionKwhPer100Km).toBe(20)
  })

  it('falls back to the calibrated model and adds the aggression factor', () => {
    const result = liveRangeEstimates(
      {
        ...base,
        averageConsumptionKwhPer100Km: null,
        instantConsumptionKwhPer100Km: null,
        aggressionKwhPer100Km: 20,
      },
      0.45,
      1,
    )
    const calm = liveRangeEstimates(
      {
        ...base,
        averageConsumptionKwhPer100Km: null,
        instantConsumptionKwhPer100Km: null,
        aggressionKwhPer100Km: 0,
      },
      0.45,
      1,
    )
    expect(result.averageRangeKm).not.toBeNull()
    expect(result.averageRangeKm!).toBeLessThan(calm.averageRangeKm!)
  })

  it('is unavailable with too little data or at the reserve', () => {
    expect(liveRangeEstimates({ ...base, available: false }, 0.45, 1).averageRangeKm).toBeNull()
    expect(liveRangeEstimates({ ...base, socPercent: 5 }, 0.45, 1).instantRangeKm).toBeNull()
  })
})
