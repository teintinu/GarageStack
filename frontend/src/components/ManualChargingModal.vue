<script setup lang="ts">
import '@/assets/manualCharging.css'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import DetailModal from './DetailModal.vue'
import StationPickerPopover from './StationPickerPopover.vue'
import { chargingPlanApi, type ChargingPlan } from '@/services/chargingPlanApi'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { useErrorMessage } from '@/composables/useErrorMessage'
import { localDateKey } from '@/utils/dates'
import { parseDecimalText } from '@/utils/parseDecimal'
import { currencySymbol } from '@/utils/currency'
import { formatNumber } from '@/utils/format'

const props = defineProps<{ open: boolean; vin: string; plan?: ChargingPlan | null }>()
const emit = defineEmits<{ (e: 'close'): void; (e: 'saved'): void }>()

const { t } = useI18n()
const settings = useUiSettingsStore()
const errorMessage = useErrorMessage()

const date = ref('')
const energyText = ref('')
const priceText = ref('')
const costText = ref('')
const locationName = ref('')
const chosen = ref<[number, number] | null>(null)
const stationPickerOpen = ref(false)
const saving = ref(false)
const error = ref<string | null>(null)
const today = localDateKey(new Date())
const currency = computed(() => currencySymbol(settings.effectiveCurrency))
const editing = computed(() => props.plan != null)
const title = computed(() =>
  editing.value ? t('planner.manualCharging.editTitle') : t('planner.manualCharging.title'),
)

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
    stationPickerOpen.value = false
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
            @input="onCostInput"
          />
        </div>
      </div>
      <p class="text-muted text-xs">{{ t('planner.manualCharging.freeChargeHint') }}</p>

      <div class="form-group">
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
