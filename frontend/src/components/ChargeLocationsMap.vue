<script setup lang="ts">
import '@/assets/chargeLocations.css'
import { computed, nextTick, onUnmounted, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { LIcon, LMap, LMarker, LPopup } from '@vue-leaflet/vue-leaflet'
import type { ChargingPlan } from '@/services/chargingPlanApi'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { useLeafletMap } from '@/composables/useLeafletMap'
import { useBasemap } from '@/composables/useBasemap'
import { useReverseGeocode } from '@/composables/useReverseGeocode'
import { chargeLocations, chargePriceThresholds } from '@/utils/chargeLocations'
import { formatCurrency } from '@/utils/currency'
import { DEFAULT_MAP_CENTER, fitToPoints, type LeafletMap } from '@/utils/leaflet'

const props = defineProps<{ plans: readonly ChargingPlan[] }>()
const { t } = useI18n()
const settings = useUiSettingsStore()
const { requestPlaces, placeFor } = useReverseGeocode()
const locations = computed(() => chargeLocations(props.plans))
const priceThresholds = computed(() => chargePriceThresholds(props.plans))
const center = computed<[number, number]>(() => {
  const first = locations.value[0]
  return first ? [first.latitude, first.longitude] : DEFAULT_MAP_CENTER
})
const wrapper = useTemplateRef<HTMLElement>('wrapper')
const { mapInstance, bindMapReady } = useLeafletMap(wrapper)
useBasemap(mapInstance)

const MAP_VIEW_KEY = 'garagestack:charge-history-map-view'

interface SavedMapView {
  lat: number
  lng: number
  zoom: number
}

function readMapView(): SavedMapView | null {
  try {
    const raw = localStorage.getItem(MAP_VIEW_KEY)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Partial<SavedMapView>
    if (
      typeof parsed.lat !== 'number' ||
      typeof parsed.lng !== 'number' ||
      typeof parsed.zoom !== 'number' ||
      !Number.isFinite(parsed.lat) ||
      !Number.isFinite(parsed.lng) ||
      !Number.isFinite(parsed.zoom) ||
      parsed.lat < -90 ||
      parsed.lat > 90 ||
      parsed.lng < -180 ||
      parsed.lng > 180 ||
      parsed.zoom < 0 ||
      parsed.zoom > 22
    )
      return null
    return { lat: parsed.lat, lng: parsed.lng, zoom: parsed.zoom }
  } catch {
    return null
  }
}

function saveMapView(map: LeafletMap) {
  const center = map.getCenter()
  try {
    localStorage.setItem(
      MAP_VIEW_KEY,
      JSON.stringify({ lat: center.lat, lng: center.lng, zoom: map.getZoom() }),
    )
  } catch {
    // Private mode or disabled storage simply leaves this visit without persistence.
  }
}

function locationName(name: string): string {
  return name || t('chargeHistory.unnamedLocation')
}

function locationCity(location: { latitude: number; longitude: number }): string | null {
  return placeFor(location.latitude, location.longitude, 'city')?.city ?? null
}

function fitAll(map: LeafletMap) {
  const points = locations.value.map(
    (location) => [location.latitude, location.longitude] as [number, number],
  )
  if (points.length === 0) return
  map.invalidateSize()
  fitToPoints(map, points, 40)
}

watch(
  () =>
    locations.value.map((location) => `${location.key}:${location.latitude},${location.longitude}`),
  () => {
    requestPlaces(
      locations.value.map((location) => ({ lat: location.latitude, lng: location.longitude })),
      'city',
    )
  },
  { immediate: true },
)

watch(
  () => locations.value.length,
  async () => {
    await nextTick()
    if (mapInstance.value && !readMapView()) fitAll(mapInstance.value)
  },
)

let initialFitTimer: ReturnType<typeof setTimeout> | null = null
let viewSaveHandler: (() => void) | null = null

function onMapReady(map: LeafletMap) {
  bindMapReady(map, (ready) => {
    const saved = readMapView()
    if (saved) {
      ready.setView([saved.lat, saved.lng], saved.zoom, { animate: false })
    } else {
      fitAll(ready)
      // The map may get its final grid height just after the first layout pass.
      initialFitTimer = setTimeout(() => {
        if (mapInstance.value && !readMapView()) fitAll(mapInstance.value)
      }, 250)
    }
    viewSaveHandler = () => saveMapView(ready)
    ready.on('moveend zoomend', viewSaveHandler)
  })
}

onUnmounted(() => {
  if (initialFitTimer) clearTimeout(initialFitTimer)
  if (viewSaveHandler) mapInstance.value?.off('moveend zoomend', viewSaveHandler)
})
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
              <template v-if="locationCity(location)">
                {{ locationCity(location) }}<br />
              </template>
              {{ t('chargeHistory.chargesAtLocation', { count: location.count }) }}
              <template v-if="location.averagePrice !== null">
                <br />{{ formatCurrency(location.averagePrice, settings.effectiveCurrency) }} / kWh
              </template>
            </LPopup>
          </LMarker>
        </LMap>
      </div>
      <ul v-if="priceThresholds" class="charge-locations__legend">
        <li>
          <span class="charge-locations__dot charge-locations__dot--low"></span>
          {{
            t('chargeHistory.priceLow', {
              low: formatCurrency(priceThresholds.low, settings.effectiveCurrency),
            })
          }}
        </li>
        <li>
          <span class="charge-locations__dot charge-locations__dot--mid"></span>
          {{
            t('chargeHistory.priceMid', {
              low: formatCurrency(priceThresholds.low, settings.effectiveCurrency),
              high: formatCurrency(priceThresholds.high, settings.effectiveCurrency),
            })
          }}
        </li>
        <li>
          <span class="charge-locations__dot charge-locations__dot--high"></span>
          {{
            t('chargeHistory.priceHigh', {
              high: formatCurrency(priceThresholds.high, settings.effectiveCurrency),
            })
          }}
        </li>
      </ul>
    </template>
  </section>
</template>
