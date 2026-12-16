import { describe, expect, it } from 'vitest'
import { chargerTypeForPower, defaultTargetSoc, estimateCharging } from '@/utils/chargingCalculator'

describe('chargingCalculator', () => {
  it('calculates energy, time and cost to the target', () => {
    const estimate = estimateCharging(61, {
      activationFee: 2,
      pricePerKwh: 1.5,
      idlePricePerMinute: 0.5,
      graceMinutes: 15,
      targetSocPercent: 80,
      powerKw: 7.4,
    })
    expect(estimate.energyNeededKwh).toBeCloseTo(10.241, 3)
    expect(estimate.energyCost).toBeCloseTo(15.3615, 3)
    expect(estimate.totalCost).toBeCloseTo(17.3615, 3)
    expect(estimate.timeMinutes).toBeCloseTo(83.04, 1)
  })

  it('detects fast charging above 11 kW and picks the default target', () => {
    expect(chargerTypeForPower(11)).toBe('slow')
    expect(chargerTypeForPower(11.1)).toBe('fast')
    expect(defaultTargetSoc('fast')).toBe(80)
    expect(defaultTargetSoc('slow')).toBe(100)
  })
})
