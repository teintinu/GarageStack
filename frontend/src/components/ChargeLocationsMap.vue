<script setup lang="ts">
import '@/assets/chargeLocations.css'
import { computed, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'
import { LIcon, LMap, LMarker, LPopup } from '@vue-leaflet/vue-leaflet'
import type { ChargingPlan } from '@/services/chargingPlanApi'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { useLeafletMap } from '@/composables/useLeafletMap'
import { useBasemap } from '@/composables/useBasemap'
import { chargeLocations } from '@/utils/chargeLocations'
import { formatCurrency } from '@/utils/currency'
import { DEFAULT_MAP_CENTER, fitToPoints, type LeafletMap } from '@/utils/leaflet'

const props = defineProps<{ plans: readonly ChargingPlan[] }>()
const { t } = useI18n()
const settings = useUiSettingsStore()
const locations = computed(() => chargeLocations(props.plans))
const center = computed<[number, number]>(() => {
  const first = locations.value[0]
  return first ? [first.latitude, first.longitude] : DEFAULT_MAP_CENTER
})
const wrapper = useTemplateRef<HTMLElement>('wrapper')
const { mapInstance, bindMapReady } = useLeafletMap(wrapper)
useBasemap(mapInstance)

function locationName(name: string): string {
  return name || t('chargeHistory.unnamedLocation')
}

function onMapReady(map: LeafletMap) {
  bindMapReady(map, (ready) => {
    fitToPoints(
      ready,
      locations.value.map((location) => [location.latitude, location.longitude]),
      40,
    )
  })
}
</script>

<template>
  <section class="charge-locations">
    <h2>{{ t('chargeHistory.mapTitle') }}</h2>
    <p v-if="locations.length === 0" class="text-muted text-sm">
      {{ t('chargeHistory.mapEmpty') }}
    </p>
    <template v-else>
      <div ref="wrapper" class="charge-locations__map">
        <LMap :zoom="6" :center="center" @ready="onMapReady">
          <LMarker
            v-for="location in locations"
            :key="location.key"
            :lat-lng="[location.latitude, location.longitude]"
            :title="locationName(location.name)"
          >
            <LIcon
              :icon-size="[34, 34]"
              :icon-anchor="[17, 17]"
              :class-name="`charge-location-marker charge-location-marker--${location.level}`"
            >
              <span>{{ location.count }}</span>
            </LIcon>
            <LPopup>
              <strong>{{ locationName(location.name) }}</strong><br />
              {{ t('chargeHistory.chargesAtLocation', { count: location.count }) }}
              <template v-if="location.averagePrice !== null">
                <br />{{ formatCurrency(location.averagePrice, settings.effectiveCurrency) }} / kWh
              </template>
            </LPopup>
          </LMarker>
        </LMap>
      </div>
      <ul class="charge-locations__legend">
        <li>
          <span class="charge-locations__dot charge-locations__dot--low"></span>
          {{ t('chargeHistory.priceLow') }}
        </li>
        <li>
          <span class="charge-locations__dot charge-locations__dot--mid"></span>
          {{ t('chargeHistory.priceMid') }}
        </li>
        <li>
          <span class="charge-locations__dot charge-locations__dot--high"></span>
          {{ t('chargeHistory.priceHigh') }}
        </li>
      </ul>
    </template>
  </section>
</template>
