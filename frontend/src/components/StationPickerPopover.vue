<script setup lang="ts">
import '@/assets/manualCharging.css'
import { computed, onUnmounted, ref, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { LIcon, LMap, LMarker } from '@vue-leaflet/vue-leaflet'
import type { LeafletMouseEvent } from 'leaflet'
import { chargingPlanApi } from '@/services/chargingPlanApi'
import {
  mapApi,
  type ChargingStation,
  type MapSearchResult,
  type NearbyPlace,
} from '@/services/mapApi'
import { useVehicleStore } from '@/stores/vehicle'
import { useLeafletMap } from '@/composables/useLeafletMap'
import { useBasemap } from '@/composables/useBasemap'
import { useUnits } from '@/composables/useUnits'
import { DEFAULT_MAP_CENTER, type LeafletMap } from '@/utils/leaflet'
import { formatNumber } from '@/utils/format'

const props = defineProps<{
  open: boolean
  vin: string
  selectedName: string | null
  selectedLatitude: number | null
  selectedLongitude: number | null
}>()
const emit = defineEmits<{
  (e: 'close'): void
  (e: 'select', value: { name: string; latitude: number | null; longitude: number | null }): void
}>()

const { t, locale } = useI18n()
const vehicleStore = useVehicleStore()
const units = useUnits()

const name = ref('')
const chosen = ref<[number, number] | null>(null)
const stations = ref<ChargingStation[]>([])
const nearbyPlaces = ref<NearbyPlace[]>([])
const nearbyLoading = ref(false)
const nearbyError = ref(false)
const stationLoading = ref(false)
const stationError = ref(false)
const searchQuery = ref('')
const searchResults = ref<MapSearchResult[]>([])
const searchLoading = ref(false)
const searchError = ref(false)
const resolvedPlace = ref<string | null>(null)
const recentLocations = ref<
  { name: string; latitude: number | null; longitude: number | null; count: number }[]
>([])
const mapCenter = ref<[number, number]>(DEFAULT_MAP_CENTER)
const viewCenter = ref<[number, number]>(DEFAULT_MAP_CENTER)
const wrapper = useTemplateRef<HTMLElement>('wrapper')
const { mapInstance, bindMapReady } = useLeafletMap(wrapper)
useBasemap(mapInstance)

interface StationOption extends ChargingStation {
  distance: number
  power: number
}

const stationOptions = computed<StationOption[]>(() =>
  stations.value
    .map((station) => ({
      ...station,
      distance: distanceKm(
        chosen.value?.[0] ?? viewCenter.value[0],
        chosen.value?.[1] ?? viewCenter.value[1],
        station.latitude,
        station.longitude,
      ),
      power: Math.max(0, ...station.connectors.map((connector) => connector.powerKw ?? 0)),
    }))
    .sort((a, b) => a.distance - b.distance)
    .slice(0, 50),
)
const filteredStations = computed<StationOption[]>(() => {
  const query = searchQuery.value.trim().toLowerCase()
  if (!query) return stationOptions.value
  const matching = stationOptions.value.filter(
    (station) =>
      station.title.toLowerCase().includes(query) ||
      (station.addressLine ?? '').toLowerCase().includes(query) ||
      (station.town ?? '').toLowerCase().includes(query),
  )
  // A city/state search loads stations around the resolved place; their names need not contain
  // the city, so show those stations instead of an empty list.
  return matching.length > 0 ? matching : stationOptions.value
})

function distanceKm(lat1: number, lon1: number, lat2: number, lon2: number): number {
  const toRad = (degrees: number) => (degrees * Math.PI) / 180
  const dLat = toRad(lat2 - lat1)
  const dLon = toRad(lon2 - lon1)
  const a =
    Math.sin(dLat / 2) ** 2 +
    Math.cos(toRad(lat1)) * Math.cos(toRad(lat2)) * Math.sin(dLon / 2) ** 2
  return 6371 * 2 * Math.asin(Math.sqrt(a))
}

function carCenter(): [number, number] {
  const car = vehicleStore.currentStatus
  if (car?.latitude != null && car.longitude != null) return [car.latitude, car.longitude]
  return DEFAULT_MAP_CENTER
}

let stationRequest = 0

function radiusForZoom(zoom: number): number {
  if (zoom >= 12) return 10
  if (zoom >= 11) return 20
  if (zoom >= 10) return 40
  if (zoom >= 9) return 80
  return 100
}

async function loadStations(lat: number, lon: number, radiusKm = 10) {
  const request = ++stationRequest
  stationLoading.value = true
  stationError.value = false
  try {
    const result = await mapApi.chargingStations(lat, lon, radiusKm, 0, 0)
    if (request !== stationRequest) return
    stations.value = result
  } catch {
    if (request !== stationRequest) return
    stations.value = []
    stationError.value = true
  } finally {
    if (request === stationRequest) stationLoading.value = false
  }
}

async function loadRecentLocations() {
  try {
    const plans = await chargingPlanApi.list(props.vin, 50)
    const seen = new Map<
      string,
      { name: string; latitude: number | null; longitude: number | null; count: number }
    >()
    for (const plan of plans) {
      if (plan.isPrivate) continue
      const location = plan.locationName?.trim()
      if (!location) continue
      const key = location.toLowerCase()
      const existing = seen.get(key)
      if (existing) existing.count += 1
      else
        seen.set(key, {
          name: location,
          latitude: plan.gpsLatitude ?? plan.latitude,
          longitude: plan.gpsLongitude ?? plan.longitude,
          count: 1,
        })
    }
    recentLocations.value = [...seen.values()]
      .sort((a, b) => b.count - a.count || a.name.localeCompare(b.name))
      .slice(0, 10)
  } catch {
    recentLocations.value = []
  }
}

let nearbyRequest = 0

async function loadNearbyPlaces(lat: number, lon: number, radiusKm = 2) {
  const request = ++nearbyRequest
  nearbyLoading.value = true
  nearbyError.value = false
  try {
    const result = await mapApi.nearbyPlaces(lat, lon, radiusKm)
    if (request !== nearbyRequest) return
    nearbyPlaces.value = result
      .slice()
      .sort(
        (a, b) =>
          distanceKm(lat, lon, a.latitude, a.longitude) -
          distanceKm(lat, lon, b.latitude, b.longitude),
      )
      .slice(0, 20)
  } catch {
    if (request !== nearbyRequest) return
    nearbyPlaces.value = []
    nearbyError.value = true
  } finally {
    if (request === nearbyRequest) nearbyLoading.value = false
  }
}

function selectNearbyPlace(place: NearbyPlace) {
  chosen.value = [place.latitude, place.longitude]
  name.value = place.name
  moveMapTo(chosen.value)
}

function selectSearchResult(place: MapSearchResult) {
  chosen.value = [place.latitude, place.longitude]
  name.value = place.name?.trim() || place.displayName
  moveMapTo(chosen.value)
  void loadStations(place.latitude, place.longitude)
  void loadNearbyPlaces(place.latitude, place.longitude, 2)
}

function useSearchQueryAsName() {
  const query = searchQuery.value.trim()
  if (!query) return
  name.value = query
  searchError.value = false
}

watch(
  () => props.open,
  (open) => {
    if (!open) return
    name.value = props.selectedName ?? ''
    chosen.value =
      props.selectedLatitude !== null && props.selectedLongitude !== null
        ? [props.selectedLatitude, props.selectedLongitude]
        : null
    searchQuery.value = ''
    searchResults.value = []
    searchError.value = false
    resolvedPlace.value = null
    stations.value = []
    errorReset()
    const center = chosen.value ?? carCenter()
    mapCenter.value = center
    viewCenter.value = center
    void loadStations(center[0], center[1], radiusForZoom(13))
    void loadNearbyPlaces(center[0], center[1], 2)
    void loadRecentLocations()
  },
)

function errorReset() {
  searchError.value = false
}

function moveMapTo(center: [number, number]) {
  mapCenter.value = center
  viewCenter.value = center
  mapInstance.value?.setView(center, 13)
}

let moveTimer: ReturnType<typeof setTimeout> | null = null

function onMapMove() {
  if (moveTimer) clearTimeout(moveTimer)
  moveTimer = setTimeout(() => {
    const map = mapInstance.value
    if (!map || !props.open) return
    const center = map.getCenter()
    viewCenter.value = [center.lat, center.lng]
    void loadStations(center.lat, center.lng, radiusForZoom(map.getZoom()))
  }, 300)
}

function onMapReady(map: LeafletMap) {
  bindMapReady(map)
  map.on('moveend zoomend', onMapMove)
}

onUnmounted(() => {
  if (moveTimer) clearTimeout(moveTimer)
  mapInstance.value?.off('moveend zoomend', onMapMove)
})

function onMapClick(event: LeafletMouseEvent) {
  chosen.value = [event.latlng.lat, event.latlng.lng]
  viewCenter.value = chosen.value
  void loadStations(event.latlng.lat, event.latlng.lng)
}

function selectStation(station: StationOption) {
  chosen.value = [station.latitude, station.longitude]
  name.value = station.title
  moveMapTo(chosen.value)
}

function selectRecentLocation(location: {
  name: string
  latitude: number | null
  longitude: number | null
}) {
  name.value = location.name
  if (location.latitude !== null && location.longitude !== null) {
    chosen.value = [location.latitude, location.longitude]
    moveMapTo(chosen.value)
  } else {
    chosen.value = null
  }
}

function onNameInput() {
  const typed = name.value.trim().toLowerCase()
  const match = recentLocations.value.find((location) => location.name.toLowerCase() === typed)
  if (match) selectRecentLocation(match)
}

async function searchPlace() {
  const query = searchQuery.value.trim()
  if (query.length < 2 || searchLoading.value) return
  searchLoading.value = true
  searchError.value = false
  resolvedPlace.value = null
  try {
    const results = await mapApi.searchPlaces(query, locale.value, 5)
    searchResults.value = results
    const place = results[0]
    if (!place) {
      searchError.value = true
      return
    }
    resolvedPlace.value = place.displayName
    const center: [number, number] = [place.latitude, place.longitude]
    moveMapTo(center)
    await loadStations(center[0], center[1])
    void loadNearbyPlaces(center[0], center[1], 2)
  } catch {
    searchError.value = true
  } finally {
    searchLoading.value = false
  }
}

function onSearchInput() {
  resolvedPlace.value = null
  searchResults.value = []
  searchError.value = false
}

function locateMe() {
  if (!('geolocation' in navigator)) {
    searchError.value = true
    return
  }
  searchError.value = false
  navigator.geolocation.getCurrentPosition(
    (position) => {
      const center: [number, number] = [position.coords.latitude, position.coords.longitude]
      moveMapTo(center)
      chosen.value = center
      void loadStations(center[0], center[1])
      void loadNearbyPlaces(center[0], center[1], 2)
    },
    () => {
      searchError.value = true
    },
    { enableHighAccuracy: true, timeout: 15_000 },
  )
}

function stationPower(power: number): string {
  return `${formatNumber(power, 1)} kW`
}

function stationDistance(value: number): string {
  return units.value.format('distance', value) ?? ''
}

function close() {
  emit('close')
}

function confirm() {
  emit('select', {
    name: name.value.trim(),
    latitude: chosen.value?.[0] ?? null,
    longitude: chosen.value?.[1] ?? null,
  })
  emit('close')
}
</script>

<template>
  <Teleport to="body">
    <div v-if="open" class="station-picker-backdrop" @click.self="close">
      <div
        class="station-picker-popover"
        role="dialog"
        aria-modal="true"
        :aria-label="t('planner.manualCharging.pickerTitle')"
        @keydown.enter.prevent
      >
        <div class="station-picker-popover__header">
          <h3>{{ t('planner.manualCharging.pickerTitle') }}</h3>
          <button type="button" class="dialog-close" :aria-label="t('common.close')" @click="close">
            <font-awesome-icon icon="xmark" />
          </button>
        </div>

        <div class="station-picker-popover__body station-picker-popover__body--split">
          <aside class="station-picker-popover__side">
            <div class="form-group">
              <label for="station-picker-name">{{ t('planner.manualCharging.location') }}</label>
              <input
                id="station-picker-name"
                v-model="name"
                type="text"
                class="form-control"
                maxlength="200"
                :placeholder="t('planner.manualCharging.locationPlaceholder')"
                @input="onNameInput"
              />
              <p class="text-muted text-xs">{{ t('planner.manualCharging.manualPlaceHint') }}</p>
              <div v-if="recentLocations.length > 0" class="manual-charging__recent">
                <span class="text-xs text-muted">
                  {{ t('planner.manualCharging.recentLocations') }}
                </span>
                <div class="station-picker-popover__used-list">
                  <button
                    v-for="location in recentLocations"
                    :key="location.name"
                    type="button"
                    class="manual-charging__station"
                    :class="{
                      'manual-charging__station--selected': name === location.name,
                    }"
                    @click="selectRecentLocation(location)"
                  >
                    <span class="manual-charging__station-icon">
                      <font-awesome-icon icon="charging-station" />
                    </span>
                    <span class="manual-charging__station-text">
                      <span class="manual-charging__station-name">{{ location.name }}</span>
                      <span class="text-muted text-xs">
                        {{ t('chargeHistory.chargesAtLocation', { count: location.count }) }}
                      </span>
                    </span>
                  </button>
                </div>
              </div>
            </div>
            <div class="manual-charging__recent">
              <span class="text-xs text-muted">{{ t('planner.manualCharging.nearbyPlaces') }}</span>
              <p v-if="nearbyLoading" class="text-muted text-xs">
                {{ t('common.loading') }}
              </p>
              <p v-else-if="nearbyError" class="text-danger text-xs">
                {{ t('planner.manualCharging.nearbyPlacesError') }}
              </p>
              <p v-else-if="nearbyPlaces.length === 0" class="text-muted text-xs">
                {{ t('planner.manualCharging.nearbyPlacesEmpty') }}
              </p>
              <div v-else class="station-picker-popover__used-list">
                <button
                  v-for="place in nearbyPlaces"
                  :key="place.id"
                  type="button"
                  class="manual-charging__station"
                  :class="{ 'manual-charging__station--selected': name === place.name }"
                  @click="selectNearbyPlace(place)"
                >
                  <span class="manual-charging__station-icon">
                    <font-awesome-icon icon="location-dot" />
                  </span>
                  <span class="manual-charging__station-text">
                    <span class="manual-charging__station-name">{{ place.name }}</span>
                    <span class="text-muted text-xs">
                      {{ place.category ?? place.address ?? '' }}
                      ·
                      {{
                        stationDistance(
                          distanceKm(viewCenter[0], viewCenter[1], place.latitude, place.longitude),
                        )
                      }}
                    </span>
                  </span>
                </button>
              </div>
            </div>
          </aside>

          <section class="station-picker-popover__main">
            <div class="form-group">
              <label for="station-picker-search">{{
                t('planner.manualCharging.searchLabel')
              }}</label>
              <div class="manual-charging__search-row">
                <input
                  id="station-picker-search"
                  v-model="searchQuery"
                  type="search"
                  class="form-control"
                  :placeholder="t('planner.manualCharging.searchPlaceholder')"
                  @input="onSearchInput"
                />
                <button
                  type="button"
                  class="btn btn-secondary"
                  :disabled="searchLoading || searchQuery.trim().length < 2"
                  @click="searchPlace"
                >
                  <font-awesome-icon icon="magnifying-glass" />
                  {{ t('planner.manualCharging.searchAction') }}
                </button>
              </div>
              <p v-if="resolvedPlace" class="text-muted text-xs">
                {{ t('planner.manualCharging.searchNear', { place: resolvedPlace }) }}
              </p>
              <p v-else-if="searchError" class="text-danger text-sm">
                {{ t('planner.manualCharging.searchError') }}
              </p>
              <button
                v-if="searchError && searchQuery.trim().length >= 2"
                type="button"
                class="btn btn-secondary btn-sm"
                @click="useSearchQueryAsName"
              >
                {{ t('planner.manualCharging.useSearchAsName', { name: searchQuery.trim() }) }}
              </button>
            </div>

            <div class="station-picker-popover__tools">
              <button type="button" class="btn btn-secondary btn-sm" @click="locateMe">
                <font-awesome-icon icon="location-dot" />
                {{ t('planner.manualCharging.useLocation') }}
              </button>
              <span class="text-muted text-xs">{{ t('planner.manualCharging.mapHint') }}</span>
            </div>

            <div ref="wrapper" class="manual-charging__map">
              <LMap :zoom="13" :center="mapCenter" @ready="onMapReady" @click="onMapClick">
                <LMarker
                  v-for="station in stationOptions"
                  :key="station.id"
                  :lat-lng="[station.latitude, station.longitude]"
                  :title="station.title"
                  @click="selectStation(station)"
                >
                  <LIcon
                    :icon-size="[30, 30]"
                    :icon-anchor="[15, 15]"
                    :class-name="`manual-charging__pin${chosen?.[0] === station.latitude && chosen?.[1] === station.longitude ? ' manual-charging__pin--selected' : ''}`"
                  >
                    <span><font-awesome-icon icon="charging-station" /></span>
                  </LIcon>
                </LMarker>
                <LMarker v-if="chosen" :lat-lng="chosen">
                  <LIcon
                    :icon-size="[28, 28]"
                    :icon-anchor="[14, 14]"
                    class-name="manual-charging__chosen-pin"
                  >
                    <span></span>
                  </LIcon>
                </LMarker>
              </LMap>
            </div>

            <div class="station-picker-popover__results">
              <div v-if="searchResults.length > 0" class="station-picker-popover__search-results">
                <span class="text-xs text-muted">{{
                  t('planner.manualCharging.searchResults')
                }}</span>
                <button
                  v-for="place in searchResults"
                  :key="`${place.latitude},${place.longitude},${place.displayName}`"
                  type="button"
                  class="manual-charging__station"
                  :class="{
                    'manual-charging__station--selected':
                      name === (place.name?.trim() || place.displayName),
                  }"
                  @click="selectSearchResult(place)"
                >
                  <span class="manual-charging__station-icon">
                    <font-awesome-icon icon="location-dot" />
                  </span>
                  <span class="manual-charging__station-text">
                    <span class="manual-charging__station-name">{{
                      place.name?.trim() || place.displayName
                    }}</span>
                    <span class="text-muted text-xs">{{ place.displayName }}</span>
                  </span>
                </button>
              </div>
              <p v-if="stationLoading" class="text-muted text-sm">{{ t('common.loading') }}</p>
              <p v-else-if="stationError" class="text-danger text-sm">
                {{ t('planner.manualCharging.stationError') }}
              </p>
              <ul v-else-if="filteredStations.length > 0" class="manual-charging__stations">
                <li v-for="station in filteredStations" :key="station.id">
                  <button
                    type="button"
                    class="manual-charging__station"
                    :class="{
                      'manual-charging__station--selected':
                        chosen?.[0] === station.latitude && chosen?.[1] === station.longitude,
                    }"
                    @click="selectStation(station)"
                  >
                    <span class="manual-charging__station-icon">
                      <font-awesome-icon icon="charging-station" />
                    </span>
                    <span class="manual-charging__station-text">
                      <span class="manual-charging__station-name">{{ station.title }}</span>
                      <span class="text-muted text-xs">
                        {{ station.addressLine ?? station.town ?? '' }}
                        <template v-if="station.power > 0">
                          · {{ stationPower(station.power) }}
                        </template>
                        <template v-if="station.distance > 0">
                          · {{ stationDistance(station.distance) }}
                        </template>
                      </span>
                    </span>
                  </button>
                </li>
              </ul>
              <p v-else-if="stationOptions.length > 0" class="text-muted text-sm">
                {{ t('planner.manualCharging.noSearchResults') }}
              </p>
              <p v-else class="text-muted text-sm">
                {{ t('planner.manualCharging.noStations') }}
              </p>
            </div>
          </section>
        </div>

        <div class="station-picker-popover__footer">
          <button type="button" class="btn btn-outline-secondary" @click="close">
            {{ t('common.cancel') }}
          </button>
          <button type="button" class="btn btn-primary" @click="confirm">
            {{ t('planner.manualCharging.usePlace') }}
          </button>
        </div>
      </div>
    </div>
  </Teleport>
</template>
