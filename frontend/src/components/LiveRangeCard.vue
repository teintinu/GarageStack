<script setup lang="ts">
import '@/assets/liveRange.css'
import { onMounted, onUnmounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { liveRangeApi } from '@/services/liveRangeApi'
import { useUnits } from '@/composables/useUnits'
import { liveRangeEstimates, type LiveRangeEstimates } from '@/utils/liveRange'
import { formatNumber } from '@/utils/format'

const props = defineProps<{
  vin: string | null
  auxKw: number
  calibrationFactor: number
  refreshKey?: string | null
}>()

const { t } = useI18n()
const units = useUnits()
const estimates = ref<LiveRangeEstimates | null>(null)
const trend = ref<'up' | 'down' | 'flat' | null>(null)
let previousInstant: number | null = null
let timer: ReturnType<typeof setInterval> | null = null

function formatRange(value: number): string {
  return units.value.format('distance', value) ?? `${formatNumber(value, 0)} km`
}

function formatConsumption(value: number): string {
  return (
    units.value.format('energyPerDistance', value * 10) ?? `${formatNumber(value, 1)} kWh/100 km`
  )
}

async function load() {
  if (!props.vin) return
  try {
    const result = await liveRangeApi.get(props.vin)
    const next = liveRangeEstimates(result, props.auxKw, props.calibrationFactor)
    if (!result.available || (next.instantRangeKm === null && next.averageRangeKm === null)) {
      estimates.value = null
      trend.value = null
      previousInstant = null
      return
    }
    if (next.instantRangeKm !== null && previousInstant !== null) {
      const difference = next.instantRangeKm - previousInstant
      trend.value = Math.abs(difference) < 1 ? 'flat' : difference > 0 ? 'up' : 'down'
    } else {
      trend.value = null
    }
    previousInstant = next.instantRangeKm
    estimates.value = next
  } catch {
    // Keeps the last figure while the API or the connection is briefly unavailable.
  }
}

watch(
  () => props.vin,
  () => {
    estimates.value = null
    trend.value = null
    previousInstant = null
    void load()
  },
)

watch(
  () => props.refreshKey,
  () => void load(),
)

onMounted(() => {
  void load()
  timer = setInterval(() => void load(), 10_000)
})

onUnmounted(() => {
  if (timer) clearInterval(timer)
})
</script>

<template>
  <section
    v-if="estimates && (estimates.instantRangeKm !== null || estimates.averageRangeKm !== null)"
    class="card live-range-card"
  >
    <div class="live-range-card__grid">
      <div v-if="estimates.instantRangeKm !== null" class="live-range-card__item">
        <span class="live-range-card__label">{{ t('home.instantRange') }}</span>
        <strong class="live-range-card__value">{{ formatRange(estimates.instantRangeKm) }}</strong>
        <span class="live-range-card__meta">
          <template v-if="trend">
            <font-awesome-icon
              :icon="trend === 'up' ? 'arrow-trend-up' : 'arrow-trend-down'"
              :class="`live-range-card__trend live-range-card__trend--${trend}`"
            />
            {{ t(`home.rangeTrend.${trend}`) }} ·
          </template>
          {{ formatConsumption(estimates.instantConsumptionKwhPer100Km ?? 0) }}
        </span>
      </div>
      <div v-if="estimates.averageRangeKm !== null" class="live-range-card__item">
        <span class="live-range-card__label">{{ t('home.averageRange15') }}</span>
        <strong class="live-range-card__value">{{ formatRange(estimates.averageRangeKm) }}</strong>
        <span class="live-range-card__meta">
          {{ formatConsumption(estimates.averageConsumptionKwhPer100Km ?? 0) }}
        </span>
      </div>
    </div>
    <p class="live-range-card__note">{{ t('home.rangeReserveNote') }}</p>
  </section>
</template>
