import { defineStore } from 'pinia'
import { ref } from 'vue'
import { chargeLimitApi } from '@/services/chargeLimitApi'
import { useVehicleStore } from '@/stores/vehicle'

/**
 * The charging limit selected for the active car, shared by the charge tab and the top bar.
 * The value is saved on the server as soon as it is toggled; other browsers read it again.
 */
export const useChargeLimitStore = defineStore('chargeLimit', () => {
  const vehicleStore = useVehicleStore()
  const targetSocPercent = ref<80 | 100>(80)
  const autoStop = ref(true)
  const error = ref(false)
  let fetchRequest = 0
  let saveRequest = 0

  async function fetchLimit(vin: string) {
    const request = ++fetchRequest
    try {
      const limit = await chargeLimitApi.get(vin)
      if (request !== fetchRequest || vehicleStore.isForAnotherCar(vin)) return
      targetSocPercent.value = limit.targetSocPercent >= 100 ? 100 : 80
      autoStop.value = limit.autoStop
      error.value = false
    } catch {
      // Keeps the last known limit; a save reports its own failure.
    }
  }

  async function saveLimit(vin: string, target: 80 | 100, stop: boolean) {
    const request = ++saveRequest
    try {
      const saved = await chargeLimitApi.save(vin, { targetSocPercent: target, autoStop: stop })
      if (request !== saveRequest || vehicleStore.isForAnotherCar(vin)) return
      targetSocPercent.value = saved.targetSocPercent >= 100 ? 100 : 80
      autoStop.value = saved.autoStop
      error.value = false
    } catch {
      error.value = true
    }
  }

  return { targetSocPercent, autoStop, error, fetchLimit, saveLimit }
})
