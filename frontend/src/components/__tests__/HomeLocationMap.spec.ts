import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h } from 'vue'
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia, type Pinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import en from '@/locales/en.json'
import type { TelemetrySnapshot, Vehicle } from '@/services/vehicleApi'
import { useVehicleStore } from '@/stores/vehicle'
import HomeLocationMap from '../HomeLocationMap.vue'

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: vi.fn<(to: { name: string }) => void>() }),
}))
vi.mock('@vue-leaflet/vue-leaflet', () => {
  const container = defineComponent({
    setup:
      (_, { slots }) =>
      () =>
        h('div', slots.default?.()),
  })
  return { LMap: container, LMarker: container, LIcon: container }
})
vi.mock('@/composables/useBasemap', () => ({ useBasemap: () => undefined }))

enableAutoUnmount(afterEach)

const car = { id: 1, vin: 'FAKEVN00000000001', model: 'MG' } as Vehicle
const status = {
  vehicleId: 1,
  latitude: 52.09,
  longitude: 5.12,
  currentJourneyDistance: 0,
  speed: 0,
  engineRunning: false,
} as TelemetrySnapshot
const geolocation = {
  watchPosition: vi.fn<(success: PositionCallback) => number>((success) => {
    success({
      coords: { latitude: 52.1, longitude: 5.2, accuracy: 10 },
      timestamp: Date.now(),
    } as GeolocationPosition)
    return 7
  }),
  clearWatch: vi.fn<(id: number) => void>(),
}
let pinia: Pinia

describe('HomeLocationMap', () => {
  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const store = useVehicleStore(pinia)
    store.vehicles = [car]
    store.currentStatus = status
    Object.defineProperty(window.navigator, 'geolocation', {
      configurable: true,
      value: geolocation,
    })
    vi.clearAllMocks()
  })

  it('shows the car, the phone and the distance between them', async () => {
    const i18n = createI18n({ legacy: false, locale: 'en', messages: { en } })
    const wrapper = mount(HomeLocationMap, {
      global: {
        plugins: [pinia, i18n],
        stubs: { FontAwesomeIcon: true, Teleport: true },
      },
    })
    await flushPromises()
    expect(wrapper.find('.home-map-card__map').exists()).toBe(true)
    expect(wrapper.text()).toContain(en.home.distanceToPhone.replace('{distance}', ''))
    expect(geolocation.watchPosition).toHaveBeenCalledOnce()
    wrapper.unmount()
    expect(geolocation.clearWatch).toHaveBeenCalledWith(7)
  })
})
