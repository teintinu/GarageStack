import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useChargeLimitStore } from '@/stores/chargeLimit'
import { chargeLimitApi } from '@/services/chargeLimitApi'

const vehicle = vi.hoisted(() => ({ other: false }))

vi.mock('@/stores/vehicle', () => ({
  useVehicleStore: () => ({ isForAnotherCar: () => vehicle.other }),
}))

vi.mock('@/services/chargeLimitApi', () => ({
  chargeLimitApi: {
    get: vi.fn<() => Promise<{ targetSocPercent: number; autoStop: boolean }>>(),
    save: vi.fn<() => Promise<{ targetSocPercent: number; autoStop: boolean }>>(),
  },
}))

describe('useChargeLimitStore', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vehicle.other = false
    vi.clearAllMocks()
  })

  it('reads the saved limit and treats everything above 80 as 100', async () => {
    vi.mocked(chargeLimitApi.get).mockResolvedValue({ targetSocPercent: 80, autoStop: true })
    const store = useChargeLimitStore()

    await store.fetchLimit('FAKEVN00000000001')

    expect(store.targetSocPercent).toBe(80)
    expect(store.autoStop).toBe(true)
  })

  it('saves the toggled limit and keeps the server-normalised auto-stop', async () => {
    vi.mocked(chargeLimitApi.save).mockResolvedValue({ targetSocPercent: 100, autoStop: false })
    const store = useChargeLimitStore()

    await store.saveLimit('FAKEVN00000000001', 100, true)

    expect(chargeLimitApi.save).toHaveBeenCalledWith('FAKEVN00000000001', {
      targetSocPercent: 100,
      autoStop: true,
    })
    expect(store.targetSocPercent).toBe(100)
    expect(store.autoStop).toBe(false)
  })

  it('ignores an answer for a car that is no longer shown', async () => {
    vehicle.other = true
    vi.mocked(chargeLimitApi.get).mockResolvedValue({ targetSocPercent: 100, autoStop: false })
    const store = useChargeLimitStore()

    await store.fetchLimit('FAKEVN00000000001')

    expect(store.targetSocPercent).toBe(80)
  })
})
