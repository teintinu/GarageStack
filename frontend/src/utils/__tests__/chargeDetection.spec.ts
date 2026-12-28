import { describe, expect, it } from 'vitest'
import type { ChargingPlan } from '@/services/chargingPlanApi'
import type { ChargingStation } from '@/services/mapApi'
import {
  lastAppAtPlace,
  nearestChargingLocation,
  nearestChargingStation,
} from '@/utils/chargeDetection'

function plan(
  id: number,
  name: string | null,
  latitude: number,
  longitude: number,
  appName: string | null,
  endedAt = '2026-08-12T11:00:00Z',
): ChargingPlan {
  return {
    id,
    startedAt: '2026-08-12T10:00:00Z',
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
    locationName: name,
    city: null,
    appName,
    latitude,
    longitude,
    gpsLatitude: null,
    gpsLongitude: null,
  }
}

const station = (id: number, latitude: number, longitude: number): ChargingStation => ({
  id,
  title: `Posto ${id}`,
  latitude,
  longitude,
  addressLine: null,
  town: null,
  operator: null,
  isOperational: true,
  numberOfPoints: null,
  connectors: [],
})

describe('charge detection', () => {
  it('picks the nearest station and previous place', () => {
    expect(
      nearestChargingStation(
        [station(1, -16.7, -49.25), station(2, -16.71, -49.24)],
        -16.708,
        -49.241,
      )?.id,
    ).toBe(2)
    expect(
      nearestChargingLocation(
        [plan(1, 'Longe', -17, -50, null), plan(2, 'Perto', -16.708, -49.241, null)],
        -16.708,
        -49.241,
        null,
      )?.name,
    ).toBe('Perto')
  })

  it('does not pick a station kilometres away and remembers a private place at the GPS point', () => {
    expect(nearestChargingStation([station(1, -6.0, -40.3)], -6.00781, -40.28648)).toBeNull()
    const home = { ...plan(7, 'Casa', -6.0078, -40.2865, null), isPrivate: true }
    expect(nearestChargingLocation([home], -6.00781, -40.28648, null)).toMatchObject({
      name: 'Casa',
      isPrivate: true,
    })
  })

  it('uses the newest app at the same place and ignores pending records', () => {
    const plans = [
      { ...plan(1, 'Posto A', -16.7, -49.2, 'App Antigo'), endedAt: '2026-08-10T11:00:00Z' },
      { ...plan(2, 'Posto A', -16.7, -49.2, 'App Novo'), endedAt: '2026-08-12T11:00:00Z' },
      { ...plan(3, 'Posto A', -16.7, -49.2, 'App Pendente'), isPending: true },
    ]
    expect(lastAppAtPlace(plans, 'Posto A', null, null, null)).toBe('App Novo')
    expect(lastAppAtPlace(plans, 'Outro', -16.7001, -49.2001, null)).toBe('App Novo')
  })
})
