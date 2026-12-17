import { describe, expect, it } from 'vitest'
import type { DailyStat } from '@/services/vehicleApi'
import { consumptionKwhPer100Km, rangeCalibration, rangeEstimates } from '@/utils/rangeModel'

describe('rangeModel', () => {
  it('gives a plausible consumption at 70 km/h, not 3.6 times too high', () => {
    expect(consumptionKwhPer100Km(70, 0.45)).toBeCloseTo(10.63, 1)
    expect(consumptionKwhPer100Km(120, 0.45)).toBeCloseTo(19.04, 1)
  })

  it('turns 61% of the 53.9 kWh battery into a range close to the car at 80 km/h', () => {
    const estimates = rangeEstimates(61, 0.45)
    const at80 = estimates.find((estimate) => estimate.speedKmh === 80)
    expect(at80?.rangeKm).toBeGreaterThan(250)
    expect(at80?.rangeKm).toBeLessThan(320)
    expect(at80?.rangeKm).toBeGreaterThan(
      estimates.find((estimate) => estimate.speedKmh === 120)!.rangeKm,
    )
    expect(at80?.fullRangeKm).toBeCloseTo((at80?.rangeKm ?? 0) / 0.61, 1)
  })

  it('calibrates from two or more usable days and ignores short or empty days', () => {
    const day = (distanceKm: number, counterTotal: number): DailyStat => ({
      date: '2026-12-01',
      evSocPercent: null,
      fuelLevelPercent: null,
      tyrePressureFrontLeft: null,
      tyrePressureFrontRight: null,
      tyrePressureRearLeft: null,
      tyrePressureRearRight: null,
      batteryVoltageLow: null,
      counterTotal,
      sinceChargeTotal: null,
      counterUnbacked: false,
      distanceKm,
      exteriorTemperature: null,
    })

    expect(rangeCalibration([day(0, 0), day(80, 12)], 0.45)).toEqual({
      factor: 1,
      averageKwhPer100Km: null,
      days: 1,
    })
    const calibrated = rangeCalibration([day(80, 12), day(120, 15)], 0.45)
    expect(calibrated.days).toBe(2)
    expect(calibrated.averageKwhPer100Km).toBeCloseTo(13.5, 5)
    expect(calibrated.factor).toBeGreaterThan(1)
  })
})
