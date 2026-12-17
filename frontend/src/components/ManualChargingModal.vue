<script setup lang="ts">
import '@/assets/manualCharging.css'
import { computed, ref, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { LIcon, LMap, LMarker } from '@vue-leaflet/vue-leaflet'
import type { LeafletMouseEvent } from 'leaflet'
import DetailModal from './DetailModal.vue'
import { chargingPlanApi, type ChargingPlan } from '@/services/chargingPlanApi'
import { mapApi, type ChargingStation } from '@/services/mapApi'
import { useVehicleStore } from '@/stores/vehicle'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { useErrorMessage } from '@/composables/useErrorMessage'
import { useLeafletMap } from '@/composables/useLeafletMap'
import { useBasemap } from '@/composables/useBasemap'
import { useUnits } from '@/composables/useUnits'
import { localDateKey } from '@/utils/dates'
import { parseDecimalText } from '@/utils/parseDecimal'
import { currencySymbol } from '@/utils/currency'
import { DEFAULT_MAP_CENTER, type LeafletMap } from '@/utils/leaflet'
import { formatNumber } from '@/utils/format'

const props = defineProps<{ open: boolean; vin: string; plan?: ChargingPlan | null }>()
const emit = defineEmits<{ (e: 'close'): void; (e: 'saved'): void }>()

const { t, locale } = useI18n()
const vehicleStore = useVehicleStore()
const settings = useUiSettingsStore()
const units = useUnits()
const errorMessage = useErrorMessage()

const date = ref('')
const energyText = ref('')
const priceText = ref('')
const costText = ref('')
const locationName = ref('')
const chosen = ref<[number, number] | null>(null)
const stations = ref<ChargingStation[]>([])
const recentLocations = ref<{ name: string; latitude: number | null; longitude: number | null }[]>(
  [],
)
const stationLoading = ref(false)
const stationError = ref(false)
const searchQuery = ref('')
const searchLoading = ref(false)
const searchError = ref(false)
const resolvedPlace = ref<string | null>(null)
const mapCenter = ref<[number, number]>(DEFAULT_MAP_CENTER)
const saving = ref(false)
const error = ref<string | null>(null)
const today = localDateKey(new Date())
const currency = computed(() => currencySymbol(settings.effectiveCurrency))
const editing = computed(() => props.plan != null)
const title = computed(() =>
  editing.value ? t('planner.manualCharging.editTitle') : t('planner.manualCharging.title'),
)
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
      distance:
        chosen.value === null
          ? 0
          : distanceKm(chosen.value[0], chosen.value[1], station.latitude, station.longitude),
      power: Math.max(0, ...station.connectors.map((connector) => connector.powerKw ?? 0)),
    }))
    .sort((a, b) => a.distance - b.distance)
    .slice(0, 30),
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
  // A city/state search moves the map and loads stations there; their names need not contain
  // the city, so show every station near the resolved place instead of an empty list.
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

async function loadStations(lat: number, lon: number) {
  stationLoading.value = true
  stationError.value = false
  try {
    stations.value = await mapApi.chargingStations(lat, lon, 10, 0, 0)
  } catch {
    stations.value = []
    stationError.value = true
  } finally {
    stationLoading.value = false
  }
}

async function loadRecentLocations() {
  try {
    const plans = await chargingPlanApi.list(props.vin, 50)
    const seen = new Map<
      string,
      { name: string; latitude: number | null; longitude: number | null }
    >()
    for (const plan of plans) {
      const name = plan.locationName?.trim()
      if (!name) continue
      const key = name.toLowerCase()
      if (seen.has(key)) continue
      seen.set(key, { name, latitude: plan.latitude, longitude: plan.longitude })
    }
    recentLocations.value = [...seen.values()].slice(0, 8)
  } catch {
    recentLocations.value = []
  }
}

watch(
  () => props.open,
  (open) => {
    if (!open) return
    const plan = props.plan
    date.value = localDateKey(new Date())
    energyText.value = ''
    priceText.value = ''
    costText.value = ''
    locationName.value = ''
    chosen.value = null
    stations.value = []
    searchQuery.value = ''
    searchError.value = false
    resolvedPlace.value = null
    error.value = null
    if (plan) {
      const started = new Date(plan.startedAt)
      date.value = localDateKey(
        new Date(started.getUTCFullYear(), started.getUTCMonth(), started.getUTCDate()),
      )
      energyText.value = plan.energyKwh !== null ? formatNumber(plan.energyKwh, 2) : ''
      costText.value = plan.totalCost !== null ? formatNumber(plan.totalCost, 2) : ''
      priceText.value =
        plan.energyKwh !== null && plan.energyKwh > 0 && plan.totalCost !== null
          ? formatNumber(plan.totalCost / plan.energyKwh, 3)
          : ''
      locationName.value = plan.locationName ?? ''
      if (plan.latitude !== null && plan.longitude !== null) {
        chosen.value = [plan.latitude, plan.longitude]
      }
    }
    const center = chosen.value ?? carCenter()
    mapCenter.value = center
    void loadStations(center[0], center[1])
    void loadRecentLocations()
  },
)

function setDecimal(field: { value: string }, value: number, decimals: number) {
  if (!Number.isFinite(value)) return
  field.value = formatNumber(Math.max(0, value), decimals)
}

// Any two of energy, price per kWh and total are enough; the third follows on each keystroke.
function onEnergyInput() {
  const energy = parseDecimalText(energyText.value)
  const price = parseDecimalText(priceText.value)
  const cost = parseDecimalText(costText.value)
  if (!(energy > 0)) return
  if (price > 0) setDecimal(costText, energy * price, 2)
  else if (cost > 0) setDecimal(priceText, cost / energy, 3)
}

function onPriceInput() {
  const energy = parseDecimalText(energyText.value)
  const price = parseDecimalText(priceText.value)
  const cost = parseDecimalText(costText.value)
  if (!(price > 0)) return
  if (energy > 0) setDecimal(costText, energy * price, 2)
  else if (cost > 0) setDecimal(energyText, cost / price, 2)
}

function onCostInput() {
  const energy = parseDecimalText(energyText.value)
  const price = parseDecimalText(priceText.value)
  const cost = parseDecimalText(costText.value)
  if (!(cost > 0)) return
  if (energy > 0) setDecimal(priceText, cost / energy, 3)
  else if (price > 0) setDecimal(energyText, cost / price, 2)
}

function moveMapTo(center: [number, number]) {
  mapCenter.value = center
  mapInstance.value?.setView(center, 13)
}

async function searchPlace() {
  const query = searchQuery.value.trim()
  if (query.length < 2 || searchLoading.value) return
  searchLoading.value = true
  searchError.value = false
  resolvedPlace.value = null
  try {
    const results = await mapApi.searchPlaces(query, locale.value, 5)
    const place = results[0]
    if (!place) {
      searchError.value = true
      return
    }
    resolvedPlace.value = place.displayName
    const center: [number, number] = [place.latitude, place.longitude]
    moveMapTo(center)
    await loadStations(center[0], center[1])
  } catch {
    searchError.value = true
  } finally {
    searchLoading.value = false
  }
}

function onSearchInput() {
  resolvedPlace.value = null
  searchError.value = false
}

function close() {
  if (saving.value) return
  emit('close')
}

function onMapReady(map: LeafletMap) {
  bindMapReady(map)
}

function onMapClick(event: LeafletMouseEvent) {
  chosen.value = [event.latlng.lat, event.latlng.lng]
  locationName.value = ''
  void loadStations(event.latlng.lat, event.latlng.lng)
}

function selectStation(station: StationOption) {
  chosen.value = [station.latitude, station.longitude]
  locationName.value = station.title
  moveMapTo(chosen.value)
}

function selectRecentLocation(location: {
  name: string
  latitude: number | null
  longitude: number | null
}) {
  locationName.value = location.name
  if (location.latitude !== null && location.longitude !== null) {
    chosen.value = [location.latitude, location.longitude]
    moveMapTo(chosen.value)
  } else {
    chosen.value = null
  }
}

function onLocationNameInput() {
  const typed = locationName.value.trim().toLowerCase()
  const match = recentLocations.value.find((location) => location.name.toLowerCase() === typed)
  if (match) {
    selectRecentLocation(match)
  } else {
    chosen.value = null
  }
}

function locateMe() {
  if (!('geolocation' in navigator)) {
    error.value = t('planner.manualCharging.geoUnavailable')
    return
  }
  error.value = null
  navigator.geolocation.getCurrentPosition(
    (position) => {
      const center: [number, number] = [position.coords.latitude, position.coords.longitude]
      moveMapTo(center)
      chosen.value = center
      locationName.value = ''
      void loadStations(center[0], center[1])
    },
    () => {
      error.value = t('planner.manualCharging.geoDenied')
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

async function submit() {
  if (saving.value) return
  error.value = null
  const energy = parseDecimalText(energyText.value)
  const price = parseDecimalText(priceText.value)
  const cost = costText.value.trim() ? parseDecimalText(costText.value) : energy * price
  if (!date.value || date.value > today) {
    error.value = t('planner.manualCharging.dateInvalid')
    return
  }
  if (!(energy > 0)) {
    error.value = t('planner.manualCharging.energyInvalid')
    return
  }
  if (cost < 0) {
    error.value = t('planner.manualCharging.costInvalid')
    return
  }
  saving.value = true
  try {
    const coords = chosen.value
    const body = {
      performedAt: date.value,
      energyKwh: energy,
      totalCost: cost,
      locationName: locationName.value.trim() || null,
      latitude: coords?.[0] ?? null,
      longitude: coords?.[1] ?? null,
    }
    if (editing.value && props.plan) {
      await chargingPlanApi.updateManual(props.vin, props.plan.id, body)
    } else {
      await chargingPlanApi.manual(props.vin, body)
    }
    emit('saved')
    emit('close')
  } catch (e) {
    error.value = errorMessage(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <DetailModal :open="open" :title="title" wide @close="close">
    <form
      id="manual-charging-form"
      class="form-stack"
      @submit.prevent="submit"
      @keydown.enter.prevent
    >
      <p class="text-muted text-sm">{{ t('planner.manualCharging.subtitle') }}</p>
      <div class="form-group">
        <label for="manual-charging-date">{{ t('planner.manualCharging.date') }}</label>
        <input
          id="manual-charging-date"
          v-model="date"
          type="date"
          class="form-control"
          :max="today"
          required
        />
      </div>
      <div class="manual-charging__numbers">
        <div class="form-group">
          <label for="manual-charging-energy">{{ t('planner.manualCharging.energy') }}</label>
          <input
            id="manual-charging-energy"
            v-model="energyText"
            type="text"
            inputmode="decimal"
            class="form-control"
            required
            @input="onEnergyInput"
          />
        </div>
        <div class="form-group">
          <label for="manual-charging-price">{{
            t('planner.manualCharging.price', { currency })
          }}</label>
          <input
            id="manual-charging-price"
            v-model="priceText"
            type="text"
            inputmode="decimal"
            class="form-control"
            @input="onPriceInput"
          />
        </div>
        <div class="form-group">
          <label for="manual-charging-cost">{{
            t('planner.manualCharging.cost', { currency })
          }}</label>
          <input
            id="manual-charging-cost"
            v-model="costText"
            type="text"
            inputmode="decimal"
            class="form-control"
            required
            @input="onCostInput"
          />
        </div>
      </div>

      <div class="form-group">
        <div class="manual-charging__location-head">
          <label for="manual-charging-location">{{ t('planner.manualCharging.location') }}</label>
          <button type="button" class="btn btn-secondary btn-sm" @click="locateMe">
            <font-awesome-icon icon="location-dot" />
            {{ t('planner.manualCharging.useLocation') }}
          </button>
        </div>
        <input
          id="manual-charging-location"
          v-model="locationName"
          type="text"
          class="form-control"
          maxlength="200"
          list="manual-charging-location-options"
          :placeholder="t('planner.manualCharging.locationPlaceholder')"
          @input="onLocationNameInput"
        />
        <datalist id="manual-charging-location-options">
          <option v-for="location in recentLocations" :key="location.name" :value="location.name" />
        </datalist>
        <div v-if="recentLocations.length > 0" class="manual-charging__recent">
          <span class="text-xs text-muted">{{ t('planner.manualCharging.recentLocations') }}</span>
          <div class="manual-charging__recent-list">
            <button
              v-for="location in recentLocations"
              :key="location.name"
              type="button"
              class="manual-charging__recent-chip"
              :class="{ 'manual-charging__recent-chip--selected': locationName === location.name }"
              @click="selectRecentLocation(location)"
            >
              {{ location.name }}
            </button>
          </div>
        </div>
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
              :icon-size="[24, 24]"
              :icon-anchor="[12, 12]"
              :class-name="`manual-charging__pin${chosen?.[0] === station.latitude && chosen?.[1] === station.longitude ? ' manual-charging__pin--selected' : ''}`"
            >
              <span></span>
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
      <p class="text-muted text-xs">{{ t('planner.manualCharging.mapHint') }}</p>

      <div class="form-group">
        <label for="manual-charging-station-search">{{
          t('planner.manualCharging.searchLabel')
        }}</label>
        <div class="manual-charging__search-row">
          <input
            id="manual-charging-station-search"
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
            <span class="manual-charging__station-name">{{ station.title }}</span>
            <span class="text-muted text-xs">
              {{ station.addressLine ?? station.town ?? '' }}
              <template v-if="station.power > 0"> · {{ stationPower(station.power) }}</template>
              <template v-if="station.distance > 0">
                · {{ stationDistance(station.distance) }}
              </template>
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

      <p v-if="error" class="text-danger text-sm" role="alert">{{ error }}</p>
    </form>
    <template #footer>
      <button type="button" class="btn btn-outline-secondary" :disabled="saving" @click="close">
        {{ t('common.cancel') }}
      </button>
      <button type="submit" form="manual-charging-form" class="btn btn-primary" :disabled="saving">
        {{ t('planner.manualCharging.submit') }}
      </button>
    </template>
  </DetailModal>
</template>
