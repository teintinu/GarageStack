<script setup lang="ts">
import '@/assets/manualCharging.css'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import DetailModal from './DetailModal.vue'
import StationPickerPopover from './StationPickerPopover.vue'
import { chargingPlanApi, type ChargingPlan } from '@/services/chargingPlanApi'
import { chargingAppsApi } from '@/services/chargingAppsApi'
import { mapApi } from '@/services/mapApi'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { useErrorMessage } from '@/composables/useErrorMessage'
import { localDateKey } from '@/utils/dates'
import { parseDecimalText } from '@/utils/parseDecimal'
import { currencySymbol } from '@/utils/currency'
import { formatNumber } from '@/utils/format'
import {
  lastAppAtPlace,
  nearestChargingLocation,
  nearestChargingStation,
} from '@/utils/chargeDetection'

const props = defineProps<{ open: boolean; vin: string; plan?: ChargingPlan | null }>()
const emit = defineEmits<{ (e: 'close'): void; (e: 'saved'): void }>()

const { t } = useI18n()
const settings = useUiSettingsStore()
const errorMessage = useErrorMessage()

const date = ref('')
const energyText = ref('')
const appEnergyText = ref('')
const priceText = ref('')
const costText = ref('')
const freeCharge = ref(false)
const isPrivate = ref(false)
const locationName = ref('')
const appName = ref('')
const appOptionsOpen = ref(false)
const usedApps = ref<{ name: string; count: number }[]>([])
const historyPlans = ref<ChargingPlan[]>([])
const chosen = ref<[number, number] | null>(null)
const stationPickerOpen = ref(false)
const saving = ref(false)
const error = ref<string | null>(null)
const today = localDateKey(new Date())
const currency = computed(() => currencySymbol(settings.effectiveCurrency))
const editing = computed(() => props.plan != null)
const isPending = computed(() => props.plan?.isPending === true)
const pendingActive = computed(() => isPending.value && props.plan?.endedAt === null)
const pendingGps = computed(() => {
  const plan = props.plan
  if (!plan || plan.gpsLatitude === null || plan.gpsLongitude === null) return null
  return `${plan.gpsLatitude.toFixed(5)}, ${plan.gpsLongitude.toFixed(5)}`
})
const title = computed(() =>
  pendingActive.value
    ? t('planner.manualCharging.pendingActiveTitle')
    : isPending.value
      ? t('planner.manualCharging.pendingTitle')
      : editing.value
        ? t('planner.manualCharging.editTitle')
        : t('planner.manualCharging.title'),
)
const subtitle = computed(() =>
  pendingActive.value
    ? t('planner.manualCharging.pendingActiveSubtitle')
    : isPending.value
      ? t('planner.manualCharging.pendingSubtitle')
      : t('planner.manualCharging.subtitle'),
)

async function loadUsedApps() {
  const plans = await chargingPlanApi.list(props.vin, 50).catch(() => [])
  const registered = await chargingAppsApi.list(props.vin).catch(() => [])
  historyPlans.value = plans
  const counts = new Map<string, { name: string; count: number }>()
  for (const plan of plans) {
    const app = plan.appName?.trim()
    if (!app) continue
    const key = app.toLowerCase()
    const existing = counts.get(key)
    if (existing) existing.count += 1
    else counts.set(key, { name: app, count: 1 })
  }
  for (const app of registered) {
    const key = app.name.toLowerCase()
    if (!counts.has(key)) counts.set(key, { name: app.name, count: 0 })
  }
  usedApps.value = [...counts.values()].sort(
    (a, b) => b.count - a.count || a.name.localeCompare(b.name),
  )
}

async function detectPlaceAndApp(plan: ChargingPlan) {
  if (isPrivate.value) return
  const latitude = plan.gpsLatitude ?? plan.latitude
  const longitude = plan.gpsLongitude ?? plan.longitude
  if (latitude === null || longitude === null) return
  if (!locationName.value.trim()) {
    try {
      const stations = await mapApi.chargingStations(latitude, longitude, 5)
      const nearest = nearestChargingStation(stations, latitude, longitude)
      if (nearest && props.open && props.plan?.id === plan.id && !locationName.value.trim()) {
        locationName.value = nearest.title
        chosen.value = [nearest.latitude, nearest.longitude]
      }
    } catch {
      // Falls back to the places already used in history.
    }
  }
  if (props.open && props.plan?.id === plan.id && !locationName.value.trim()) {
    const previous = nearestChargingLocation(historyPlans.value, latitude, longitude, plan.id)
    if (previous) {
      locationName.value = previous.name
      chosen.value = [previous.latitude, previous.longitude]
    }
  }
  if (props.open && props.plan?.id === plan.id && !appName.value.trim()) {
    const app = lastAppAtPlace(
      historyPlans.value,
      locationName.value,
      chosen.value?.[0] ?? null,
      chosen.value?.[1] ?? null,
      plan.id,
    )
    if (app) appName.value = app
  }
}

async function initialize(plan: ChargingPlan | null) {
  await loadUsedApps()
  if (plan && props.open && props.plan?.id === plan.id) await detectPlaceAndApp(plan)
}

watch(
  () => props.open,
  (open) => {
    if (!open) return
    const plan = props.plan
    date.value = localDateKey(new Date())
    energyText.value = ''
    appEnergyText.value = ''
    priceText.value = ''
    costText.value = ''
    freeCharge.value = false
    isPrivate.value = false
    locationName.value = ''
    appName.value = ''
    appOptionsOpen.value = false
    usedApps.value = []
    chosen.value = null
    stationPickerOpen.value = false
    error.value = null
    if (plan) {
      const started = new Date(plan.startedAt)
      date.value = localDateKey(
        new Date(started.getUTCFullYear(), started.getUTCMonth(), started.getUTCDate()),
      )
      energyText.value = plan.energyKwh !== null ? formatNumber(plan.energyKwh, 2) : ''
      appEnergyText.value = plan.appEnergyKwh !== null ? formatNumber(plan.appEnergyKwh, 2) : ''
      isPrivate.value = plan.isPrivate
      freeCharge.value = plan.isManual && plan.totalCost === 0
      costText.value = plan.totalCost !== null ? formatNumber(plan.totalCost, 2) : ''
      priceText.value =
        plan.energyKwh !== null && plan.energyKwh > 0 && plan.totalCost !== null
          ? formatNumber(plan.totalCost / plan.energyKwh, 3)
          : ''
      locationName.value = plan.locationName ?? ''
      appName.value = plan.appName ?? ''
      const latitude = plan.gpsLatitude ?? plan.latitude
      const longitude = plan.gpsLongitude ?? plan.longitude
      if (latitude !== null && longitude !== null) {
        chosen.value = [latitude, longitude]
      }
    }
    void initialize(plan ?? null)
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
  if (price > 0) freeCharge.value = false
  if (!(price > 0)) return
  if (energy > 0) setDecimal(costText, energy * price, 2)
  else if (cost > 0) setDecimal(energyText, cost / price, 2)
}

function onCostInput() {
  const energy = parseDecimalText(energyText.value)
  const price = parseDecimalText(priceText.value)
  const cost = parseDecimalText(costText.value)
  if (cost > 0) freeCharge.value = false
  if (!(cost > 0)) return
  if (energy > 0) setDecimal(priceText, cost / energy, 3)
  else if (price > 0) setDecimal(energyText, cost / price, 2)
}

function onFreeChargeChange() {
  if (!freeCharge.value) return
  priceText.value = '0'
  costText.value = '0'
}

function onPrivateChange() {
  if (!isPrivate.value) return
  stationPickerOpen.value = false
  const plan = props.plan
  if (plan?.gpsLatitude != null && plan.gpsLongitude != null) {
    chosen.value = [plan.gpsLatitude, plan.gpsLongitude]
  }
}

function chooseApp(value: string) {
  appName.value = value
  appOptionsOpen.value = false
}

function selectLocation(value: {
  name: string
  latitude: number | null
  longitude: number | null
}) {
  locationName.value = value.name
  chosen.value =
    value.latitude !== null && value.longitude !== null ? [value.latitude, value.longitude] : null
}

function close() {
  if (saving.value) return
  emit('close')
}

async function submit() {
  if (saving.value) return
  error.value = null
  if (pendingActive.value && props.plan) {
    const coords = chosen.value
    saving.value = true
    try {
      await chargingPlanApi.updatePendingDetails(props.vin, props.plan.id, {
        locationName: locationName.value.trim() || null,
        appName: appName.value.trim() || null,
        latitude: coords?.[0] ?? null,
        longitude: coords?.[1] ?? null,
        isPrivate: isPrivate.value,
      })
      emit('saved')
      emit('close')
    } catch (e) {
      error.value = errorMessage(e)
    } finally {
      saving.value = false
    }
    return
  }
  const energy = parseDecimalText(energyText.value)
  const price = parseDecimalText(priceText.value)
  const cost = freeCharge.value
    ? 0
    : costText.value.trim()
      ? parseDecimalText(costText.value)
      : energy * price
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
  const appEnergy = appEnergyText.value.trim() ? parseDecimalText(appEnergyText.value) : null
  if (appEnergy !== null && (!Number.isFinite(appEnergy) || appEnergy < 0)) {
    error.value = t('planner.manualCharging.appEnergyInvalid')
    return
  }
  saving.value = true
  try {
    const coords = chosen.value
    const gpsCoords =
      props.plan?.gpsLatitude != null && props.plan.gpsLongitude != null
        ? ([props.plan.gpsLatitude, props.plan.gpsLongitude] as [number, number])
        : null
    const body = {
      performedAt: date.value,
      energyKwh: energy,
      appEnergyKwh: appEnergy,
      totalCost: cost,
      locationName: locationName.value.trim() || null,
      appName: appName.value.trim() || null,
      isPrivate: isPrivate.value,
      latitude: (gpsCoords ?? coords)?.[0] ?? null,
      longitude: (gpsCoords ?? coords)?.[1] ?? null,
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
      <p class="text-muted text-sm">{{ subtitle }}</p>
      <p v-if="isPending && pendingGps" class="text-muted text-xs">
        {{ t('planner.manualCharging.pendingGps', { coords: pendingGps }) }}
      </p>
      <div class="form-group">
        <label for="manual-charging-date">{{ t('planner.manualCharging.date') }}</label>
        <input
          id="manual-charging-date"
          v-model="date"
          type="date"
          class="form-control"
          :max="today"
          :disabled="isPending"
          required
        />
      </div>
      <p v-if="pendingActive" class="text-muted text-sm">
        {{ t('planner.manualCharging.pendingActiveHint') }}
      </p>
      <div v-if="!pendingActive" class="manual-charging__numbers">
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
            @input="onCostInput"
          />
        </div>
      </div>
      <label v-if="!pendingActive" class="manual-charging__check">
        <input v-model="freeCharge" type="checkbox" @change="onFreeChargeChange" />
        <span>{{ t('planner.manualCharging.freeCharge') }}</span>
      </label>
      <p v-if="!pendingActive" class="text-muted text-xs">
        {{ t('planner.manualCharging.freeChargeHint') }}
      </p>

      <div v-if="!pendingActive" class="form-group">
        <label for="manual-charging-app-energy">{{ t('planner.manualCharging.appEnergy') }}</label>
        <input
          id="manual-charging-app-energy"
          v-model="appEnergyText"
          type="text"
          inputmode="decimal"
          class="form-control"
        />
      </div>

      <div class="form-group manual-charging__app">
        <label for="manual-charging-app">{{ t('planner.manualCharging.appLabel') }}</label>
        <input
          id="manual-charging-app"
          v-model="appName"
          type="text"
          class="form-control"
          maxlength="100"
          :placeholder="t('planner.manualCharging.appPlaceholder')"
          autocomplete="off"
          @focus="appOptionsOpen = true"
          @blur="appOptionsOpen = false"
        />
        <div
          v-if="appOptionsOpen && usedApps.length > 0"
          class="manual-charging__app-popover"
          role="listbox"
          :aria-label="t('planner.manualCharging.appLabel')"
        >
          <button
            v-for="app in usedApps"
            :key="app.name"
            type="button"
            class="manual-charging__app-option"
            :class="{ 'manual-charging__app-option--selected': appName === app.name }"
            @mousedown.prevent
            @click="chooseApp(app.name)"
          >
            <span>{{ app.name }}</span>
            <span v-if="app.count > 0" class="text-muted text-xs">({{ app.count }})</span>
          </button>
        </div>
      </div>

      <label class="manual-charging__check">
        <input v-model="isPrivate" type="checkbox" @change="onPrivateChange" />
        <span>{{ t('planner.manualCharging.privatePlace') }}</span>
      </label>

      <div v-if="!isPrivate" class="form-group">
        <label for="manual-charging-location-button">{{
          t('planner.manualCharging.location')
        }}</label>
        <button
          id="manual-charging-location-button"
          type="button"
          class="manual-charging__location-button"
          @click="stationPickerOpen = true"
        >
          <font-awesome-icon icon="location-dot" />
          <span>{{ locationName || t('planner.manualCharging.locationPlaceholder') }}</span>
        </button>
      </div>
      <div v-else class="form-group">
        <label for="manual-charging-private-name">{{
          t('planner.manualCharging.privateName')
        }}</label>
        <input
          id="manual-charging-private-name"
          v-model="locationName"
          type="text"
          class="form-control"
          maxlength="200"
          :placeholder="t('planner.manualCharging.privateNamePlaceholder')"
        />
        <p class="text-muted text-xs">{{ t('planner.manualCharging.privateHint') }}</p>
      </div>

      <p v-if="error" class="text-danger text-sm" role="alert">{{ error }}</p>
    </form>
    <template #footer>
      <button type="button" class="btn btn-outline-secondary" :disabled="saving" @click="close">
        {{ t('common.cancel') }}
      </button>
      <button type="submit" form="manual-charging-form" class="btn btn-primary" :disabled="saving">
        {{
          pendingActive
            ? t('planner.manualCharging.pendingActiveSubmit')
            : isPending
              ? t('planner.manualCharging.pendingSubmit')
              : t('planner.manualCharging.submit')
        }}
      </button>
    </template>
  </DetailModal>

  <StationPickerPopover
    :open="stationPickerOpen"
    :vin="vin"
    :selected-name="locationName || null"
    :selected-latitude="chosen?.[0] ?? null"
    :selected-longitude="chosen?.[1] ?? null"
    @close="stationPickerOpen = false"
    @select="selectLocation"
  />
</template>
