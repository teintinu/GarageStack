<script setup lang="ts">
import '@/assets/homeLocationMap.css'
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { LIcon, LMap, LMarker } from '@vue-leaflet/vue-leaflet'
import { useCarLocation } from '@/composables/useCarLocation'
import { useLeafletMap } from '@/composables/useLeafletMap'
import { useBasemap } from '@/composables/useBasemap'
import { useUnits } from '@/composables/useUnits'
import { fitToPoints, type LeafletMap } from '@/utils/leaflet'
import { distanceKm } from '@/utils/geo'

const { t } = useI18n()
const units = useUnits()
const { hasLocation, center } = useCarLocation()
const phone = ref<[number, number] | null>(null)
const phoneError = ref(false)
const phoneLoading = ref(true)
const wrapper = ref<HTMLElement | null>(null)
const { mapInstance, bindMapReady } = useLeafletMap(wrapper)
useBasemap(mapInstance)

let watchId: number | null = null

const distance = computed(() => {
  if (!hasLocation.value || !phone.value) return null
  return distanceKm(center.value, phone.value)
})

const distanceLabel = computed(() => {
  if (distance.value === null) return null
  return units.value.format('distance', distance.value) ?? null
})

function frameMap(map: LeafletMap) {
  const points: [number, number][] = []
  if (hasLocation.value) points.push(center.value)
  if (phone.value) points.push(phone.value)
  if (points.length === 0) return
  map.invalidateSize()
  if (points.length === 1) map.setView(points[0]!, 14, { animate: false })
  else fitToPoints(map, points, 36)
}

function onMapReady(map: LeafletMap) {
  bindMapReady(map, (ready) => frameMap(ready))
}

function directionsUrl(latitude: number, longitude: number): string {
  const userAgent = navigator.userAgent
  const isIOS =
    /iPad|iPhone|iPod/.test(userAgent) ||
    (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1)
  if (isIOS) return `https://maps.apple.com/?daddr=${latitude},${longitude}`
  if (/Android/i.test(userAgent)) return `geo:${latitude},${longitude}?q=${latitude},${longitude}`
  return `https://www.google.com/maps/dir/?api=1&destination=${latitude},${longitude}`
}

function openDirections() {
  if (!hasLocation.value) return
  window.location.href = directionsUrl(center.value[0], center.value[1])
}

watch(
  [center, phone, hasLocation],
  () => {
    if (mapInstance.value) frameMap(mapInstance.value)
  },
  { deep: true },
)

onMounted(() => {
  if (!('geolocation' in navigator)) {
    phoneLoading.value = false
    phoneError.value = true
    return
  }
  watchId = navigator.geolocation.watchPosition(
    (position) => {
      phone.value = [position.coords.latitude, position.coords.longitude]
      phoneLoading.value = false
      phoneError.value = false
    },
    (error) => {
      phoneLoading.value = false
      phoneError.value = true
      if (error.code === error.PERMISSION_DENIED && watchId !== null) {
        navigator.geolocation.clearWatch(watchId)
        watchId = null
      }
    },
    { enableHighAccuracy: true, maximumAge: 10_000, timeout: 30_000 },
  )
})

onUnmounted(() => {
  if (watchId !== null) navigator.geolocation.clearWatch(watchId)
})
</script>

<template>
  <section class="card home-map-card">
    <div class="home-map-card__head">
      <h2>
        <button
          type="button"
          class="home-map-card__title"
          :disabled="!hasLocation"
          @click="openDirections"
        >
          {{ t('home.mapTitle') }}
          <font-awesome-icon icon="diamond-turn-right" />
        </button>
      </h2>
      <span v-if="distanceLabel" class="home-map-card__distance">
        {{ t('home.distanceToPhone', { distance: distanceLabel }) }}
      </span>
      <span v-else-if="phoneLoading" class="home-map-card__status text-muted text-xs">
        {{ t('home.phoneLocationLoading') }}
      </span>
      <span v-else-if="phoneError" class="home-map-card__status text-muted text-xs">
        {{ t('home.phoneLocationUnavailable') }}
      </span>
    </div>

    <div v-if="hasLocation" ref="wrapper" class="home-map-card__map">
      <LMap :zoom="14" :center="center" @ready="onMapReady">
        <LMarker :lat-lng="center" :title="t('home.carLocation')">
          <LIcon
            :icon-size="[32, 32]"
            :icon-anchor="[16, 16]"
            class-name="home-map-marker home-map-marker--car"
          >
            <span><font-awesome-icon icon="car-side" /></span>
          </LIcon>
        </LMarker>
        <LMarker v-if="phone" :lat-lng="phone" :title="t('home.phoneLocation')">
          <LIcon
            :icon-size="[32, 32]"
            :icon-anchor="[16, 16]"
            class-name="home-map-marker home-map-marker--phone"
          >
            <span><font-awesome-icon icon="mobile-screen" /></span>
          </LIcon>
        </LMarker>
      </LMap>
    </div>
    <div v-else class="home-map-card__empty">
      <font-awesome-icon icon="location-dot" />
      <span>{{ t('vehicle.locationUnavailable') }}</span>
    </div>
  </section>
</template>
