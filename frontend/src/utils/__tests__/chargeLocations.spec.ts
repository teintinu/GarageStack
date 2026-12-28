import { describe, expect, it } from 'vitest'
import { chargeLocations, chargePriceThresholds } from '@/utils/chargeLocations'

function plan(name: string | null, cost: number, energy: number) {
  return {
    locationName: name,
    latitude: -16.6,
    longitude: -49.4,
    totalCost: cost,
    energyKwh: energy,
  }
}

describe('chargeLocations', () => {
  it('groups repeated places and counts their charges', () => {
    const locations = chargeLocations([
      plan('Posto A', 20, 10),
      plan('posto a', 30, 10),
      plan('Posto B', 10, 10),
    ])
    const a = locations.find((location) => location.name === 'Posto A')
    expect(a?.count).toBe(2)
    expect(a?.averagePrice).toBeCloseTo(2.5, 5)
  })

  it('does not let a free charge lower a place average or the thresholds', () => {
    const locations = chargeLocations([plan('Gratis', 0, 10), plan('Pago', 20, 10)])
    expect(locations.find((location) => location.name === 'Gratis')?.averagePrice).toBeNull()
    expect(locations.find((location) => location.name === 'Pago')?.averagePrice).toBe(2)
    expect(chargePriceThresholds([plan('Gratis', 0, 10), plan('Pago', 20, 10)])).toBeNull()
  })

  it('uses median and one standard deviation for the three levels', () => {
    const locations = chargeLocations([
      plan('Barato', 10, 10),
      plan('Medio', 20, 10),
      plan('Caro', 30, 10),
    ])
    expect(locations.find((location) => location.name === 'Barato')?.level).toBe('low')
    expect(locations.find((location) => location.name === 'Medio')?.level).toBe('mid')
    expect(locations.find((location) => location.name === 'Caro')?.level).toBe('high')
  })

  it('returns the median plus/minus one standard deviation in currency values', () => {
    const thresholds = chargePriceThresholds([
      plan('Barato', 10, 10),
      plan('Medio', 20, 10),
      plan('Caro', 30, 10),
    ])
    expect(thresholds?.low).toBeCloseTo(2 - Math.sqrt(2 / 3), 5)
    expect(thresholds?.high).toBeCloseTo(2 + Math.sqrt(2 / 3), 5)
    expect(chargePriceThresholds([plan('Unico', 10, 10)])).toBeNull()
  })

  it('keeps locations without cost data in the middle and groups unnamed by coordinates', () => {
    const locations = chargeLocations([
      { ...plan(null, 0, 0), totalCost: null, energyKwh: null },
      { ...plan(null, 0, 0), totalCost: null, energyKwh: null },
    ])
    expect(locations).toHaveLength(1)
    expect(locations[0]?.count).toBe(2)
    expect(locations[0]?.level).toBe('mid')
  })
})
