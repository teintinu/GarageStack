import { describe, expect, it } from 'vitest'
import { chargingPowerKw, homeMode, secondsLeft } from '@/utils/homeMode'

describe('homeMode', () => {
  const base = { isCharging: null, engineRunning: null, speed: null, chargerConnected: null }

  it('shows charging before driving, plugged and parked', () => {
    expect(
      homeMode({ isCharging: true, engineRunning: true, speed: 30, chargerConnected: true }),
    ).toBe('charging')
  })

  it('shows driving when the engine runs or the car moves', () => {
    expect(homeMode({ ...base, engineRunning: true, speed: 0, chargerConnected: false })).toBe(
      'driving',
    )
    expect(homeMode({ ...base, engineRunning: false, speed: 12, chargerConnected: false })).toBe(
      'driving',
    )
  })

  it('separates a plugged car that is not charging from a parked one', () => {
    expect(homeMode({ ...base, chargerConnected: true, isCharging: false })).toBe('plugged')
    expect(homeMode({ ...base, chargerConnected: false, isCharging: false })).toBe('parked')
  })
})

describe('chargingPowerKw', () => {
  it('prefers the onboard charger and falls back to the high-voltage reading', () => {
    expect(
      chargingPowerKw({ obcPowerSinglePhase: 7.2, obcPowerThreePhase: 10.8, hvPower: 40 }),
    ).toBe(10.8)
    expect(chargingPowerKw({ obcPowerSinglePhase: 0, obcPowerThreePhase: 0, hvPower: -42 })).toBe(
      42,
    )
    expect(
      chargingPowerKw({ obcPowerSinglePhase: null, obcPowerThreePhase: null, hvPower: 0 }),
    ).toBeNull()
  })
})

describe('secondsLeft', () => {
  it('counts down to the deadline and stops at zero', () => {
    expect(secondsLeft('2026-12-16T15:00:30.000Z', Date.parse('2026-12-16T15:00:00.000Z'))).toBe(30)
    expect(secondsLeft('2026-12-16T15:00:30.000Z', Date.parse('2026-12-16T15:01:00.000Z'))).toBe(0)
    expect(secondsLeft(null, Date.now())).toBeNull()
    expect(secondsLeft('not a date', Date.now())).toBeNull()
  })
})
