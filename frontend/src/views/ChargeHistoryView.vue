<script setup lang="ts">
import '@/assets/listDetail.css'
import '@/assets/chargeHistory.css'
import { computed, onMounted, ref, useTemplateRef, watch } from 'vue'
import { storeToRefs } from 'pinia'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import { useVehicleStore } from '@/stores/vehicle'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { vehicleApi, type ChargeSession } from '@/services/vehicleApi'
import { mayPlugIn } from '@/utils/vehicleType'
import { energyGainedKwh, type ChargeEnergyContext } from '@/utils/chargeSessions'
import {
  CHARGE_HISTORY_PERIOD,
  formatPeriodRange,
  periodQuery,
  resolvePeriod,
} from '@/utils/period'
import { formatCurrency } from '@/utils/currency'
import { formatDate, formatNumber } from '@/utils/format'
import { formatDurationMs } from '@/utils/tripRows'
import { useErrorMessage } from '@/composables/useErrorMessage'
import { useReconnect } from '@/composables/useReconnect'
import { useListDetail } from '@/composables/useListDetail'
import { useChargePower } from '@/composables/useChargePower'
import { useRoomBelow } from '@/composables/useRoomBelow'
import ViewHeader from '@/components/ViewHeader.vue'
import StatusCard from '@/components/StatusCard.vue'
import CardInfoWrap from '@/components/CardInfoWrap.vue'
import ChargeSessionItem from '@/components/ChargeSessionItem.vue'
import ChargeSessionDetail from '@/components/ChargeSessionDetail.vue'
import DetailModal from '@/components/DetailModal.vue'
import PeriodFilterPanel from '@/components/PeriodFilterPanel.vue'
import AddIcon from '@/components/AddIcon.vue'
import ManualChargingModal from '@/components/ManualChargingModal.vue'
import ChargeLocationsMap from '@/components/ChargeLocationsMap.vue'
import ChargingAppsCard from '@/components/ChargingAppsCard.vue'
import { chargingPlanApi, type ChargingPlan } from '@/services/chargingPlanApi'
import { newestFinishedCharges, newestPendingCharges } from '@/utils/chargingPlans'
import { useConnection } from '@/composables/useConnection'
import { useReverseGeocode } from '@/composables/useReverseGeocode'

const { t } = useI18n()
const connection = useConnection()
const { requestPlaces, placeFor } = useReverseGeocode()
const router = useRouter()
const vehicleStore = useVehicleStore()
const errorMessage = useErrorMessage()
const sessions = ref<ChargeSession[]>([])
const plans = ref<ChargingPlan[]>([])
const registeredPlans = computed(() => newestFinishedCharges(plans.value))
const pendingPlans = computed(() => newestPendingCharges(plans.value))
const appNames = computed(() => {
  const counts = new Map<string, number>()
  for (const plan of registeredPlans.value) {
    const app = plan.appName?.trim()
    if (app) counts.set(app, (counts.get(app) ?? 0) + 1)
  }
  return [...counts.entries()]
    .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
    .map(([name]) => name)
})
const filteredRegisteredPlans = computed(() => {
  if (appFilter.value === 'all') return registeredPlans.value
  if (appFilter.value === '') return registeredPlans.value.filter((plan) => !plan.appName?.trim())
  return registeredPlans.value.filter((plan) => plan.appName?.trim() === appFilter.value)
})
const manualChargingOpen = ref(false)
const manualSaved = ref(false)
const editingPlan = ref<ChargingPlan | null>(null)
const appFilter = ref('all')
const loading = ref(false)
const loadError = ref<unknown>(null)
// Kept in the settings, as the map's period is, so the page comes back on the one it was left on.
const uiSettings = useUiSettingsStore()
const { chargeHistoryPeriod } = storeToRefs(uiSettings)
const period = computed(() =>
  resolvePeriod(chargeHistoryPeriod.value, new Date(), CHARGE_HISTORY_PERIOD.maxDays),
)

const vin = computed(() => vehicleStore.activeVin)

function formatPlanDate(plan: ChargingPlan): string {
  return formatDate(
    plan.startedAt,
    plan.isManual
      ? { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }
      : { day: 'numeric', month: 'short', year: 'numeric' },
  )
}

function planLocation(plan: ChargingPlan): string | null {
  if (plan.locationName) return plan.locationName
  const latitude = plan.gpsLatitude ?? plan.latitude
  const longitude = plan.gpsLongitude ?? plan.longitude
  if (latitude !== null && longitude !== null)
    return `${latitude.toFixed(5)}, ${longitude.toFixed(5)}`
  return null
}

function planPrice(plan: ChargingPlan): string | null {
  const energy = plan.energyKwh ?? 0
  if (energy <= 0 || plan.totalCost === null) return null
  return formatCurrency(plan.totalCost / energy, uiSettings.effectiveCurrency)
}

function planGps(plan: ChargingPlan): string | null {
  if (plan.gpsLatitude === null || plan.gpsLongitude === null) return null
  return `${plan.gpsLatitude.toFixed(5)}, ${plan.gpsLongitude.toFixed(5)}`
}

function planMapUrl(plan: ChargingPlan): string | null {
  const latitude = plan.gpsLatitude ?? plan.latitude
  const longitude = plan.gpsLongitude ?? plan.longitude
  if (latitude === null || longitude === null) return null
  return `https://www.openstreetmap.org/?mlat=${latitude}&mlon=${longitude}#map=16/${latitude}/${longitude}`
}

function planCity(plan: ChargingPlan): string | null {
  if (plan.city) return plan.city
  const latitude = plan.gpsLatitude ?? plan.latitude
  const longitude = plan.gpsLongitude ?? plan.longitude
  if (latitude === null || longitude === null) return null
  return placeFor(latitude, longitude, 'city')?.city ?? null
}

watch(
  () =>
    registeredPlans.value.map(
      (plan) =>
        `${plan.id}:${plan.gpsLatitude ?? plan.latitude}:${plan.gpsLongitude ?? plan.longitude}:${plan.city}`,
    ),
  () => {
    requestPlaces(
      registeredPlans.value
        .filter(
          (plan) =>
            !plan.city &&
            (plan.gpsLatitude ?? plan.latitude) !== null &&
            (plan.gpsLongitude ?? plan.longitude) !== null,
        )
        .map((plan) => ({
          lat: (plan.gpsLatitude ?? plan.latitude)!,
          lng: (plan.gpsLongitude ?? plan.longitude)!,
        })),
      'city',
    )
  },
  { immediate: true },
)

async function loadPlans(): Promise<void> {
  if (!vin.value) {
    plans.value = []
    return
  }
  try {
    plans.value = await chargingPlanApi.list(vin.value, 50)
  } catch {
    plans.value = []
  }
}

function onManualSaved() {
  manualSaved.value = true
  void loadPlans()
}

function openManual() {
  editingPlan.value = null
  manualChargingOpen.value = true
}

function openEdit(plan: ChargingPlan) {
  editingPlan.value = plan
  manualChargingOpen.value = true
}

function closeManual() {
  manualChargingOpen.value = false
  editingPlan.value = null
}

const energyContext = computed((): ChargeEnergyContext => ({
  vehicleType: vehicleStore.effectiveVehicleType,
  configuredCapacityKwh: vehicleStore.hvBatteryCapacityKwh,
}))

// The period's totals, as the trip log totals its trips. The energy only where the car reports kWh
// worth adding up, the time only over sessions that have ended.
const totalEnergy = computed(() => {
  const known = sessions.value
    .map((session) => energyGainedKwh(session, energyContext.value))
    .filter((kwh): kwh is number => kwh !== null)
  return known.length > 0 ? known.reduce((sum, kwh) => sum + kwh, 0) : null
})

const totalTime = computed(() => {
  const ms = sessions.value.reduce(
    (sum, { startedAt, endedAt }) =>
      endedAt ? sum + new Date(endedAt).getTime() - new Date(startedAt).getTime() : sum,
    0,
  )
  return ms > 0 ? formatDurationMs(ms, t) : null
})

// ── The session shown in detail ───────────────────────────

// Beside the list on a desktop, where a session is always shown: the newest until another is
// picked. In a dialog on a narrower one, once a session is picked.
const {
  wide,
  selected,
  inDialog,
  pick,
  clear: closeDetail,
} = useListDetail(
  (startedAt: string) => sessions.value.find((session) => session.startedAt === startedAt),
  () => sessions.value[0],
)

const power = useChargePower(vin, selected)

// The panel starts below the totals, so it is kept from reaching past the bottom of the window
// until the page scrolls it up; what does not fit scrolls inside it.
useRoomBelow(useTemplateRef<HTMLElement>('detailPanel'))

// What the detail shows, the same beside the list and in the dialog. The sessions are newest
// first, so the one before a session is the next in the list.
const detail = computed(() => {
  const session = selected.value
  if (!session) return null
  const index = sessions.value.indexOf(session)
  return {
    session,
    previous: sessions.value[index + 1] ?? null,
    energyContext: energyContext.value,
    powerPoints: power.points.value,
    powerLoading: power.loading.value,
    powerError: power.error.value,
  }
})

// A plain hybrid never charges from a plug. The menu leaves the page out for one; someone who
// opens its address anyway lands on the dashboard.
const charges = computed(() => mayPlugIn(vehicleStore.effectiveVehicleType))

async function load(): Promise<void> {
  loading.value = true
  loadError.value = null
  try {
    await vehicleStore.fetchVehicles()
    if (vehicleStore.vehiclesError) throw vehicleStore.vehiclesError
    if (!charges.value) {
      await router.replace({ name: 'dashboard' })
      return
    }
    // A period ending today asks up to now, so a session still charging is listed.
    const { fromIso, toIso } = periodQuery(period.value)
    sessions.value = vin.value
      ? await vehicleApi.chargeSessions(vin.value, fromIso, toIso ?? new Date().toISOString())
      : []
    await loadPlans()
  } catch (error) {
    loadError.value = error
  } finally {
    loading.value = false
  }
}

// Another period or car lists other sessions: the newest of those, not one picked before.
function reload() {
  closeDetail()
  void load()
}

onMounted(load)
// Back from offline: the server's sessions replace the saved ones.
useReconnect(load)
watch(() => `${period.value.first.getTime()}-${period.value.last.getTime()}`, reload)
// The first load sets the active car itself; only switching to another one loads again.
watch(vin, (now, before) => {
  if (before) reload()
})
watch(charges, (now) => {
  if (!now) void router.replace({ name: 'dashboard' })
})
</script>

<template>
  <div class="view-container">
    <ViewHeader
      :title="t('chargeHistory.title')"
      :caption="formatPeriodRange(period)"
      :subtitle="t('chargeHistory.subtitle')"
    >
      <template #actions>
        <button
          type="button"
          class="btn btn-primary"
          :disabled="!vin || !connection.reachable"
          :title="t('chargeHistory.addManual')"
          @click="openManual"
        >
          <AddIcon icon="bolt" /><span class="btn__label">{{ t('chargeHistory.addManual') }}</span>
        </button>
        <PeriodFilterPanel
          v-model="chargeHistoryPeriod"
          :options="CHARGE_HISTORY_PERIOD"
          :desc="t('chargeHistory.periodDesc')"
        />
      </template>
    </ViewHeader>

    <p v-if="manualSaved" class="charge-history__saved" role="status">
      {{ t('chargeHistory.manualSaved') }}
    </p>

    <div v-if="sessions.length > 0" class="status-grid charge-history-totals">
      <CardInfoWrap
        :title="t('chargeHistory.sessions')"
        :description="t('chargeHistory.cardDesc.sessions')"
      >
        <StatusCard
          icon="plug-circle-bolt"
          :label="t('chargeHistory.sessions')"
          :value="sessions.length"
        />
      </CardInfoWrap>
      <CardInfoWrap
        v-if="totalEnergy !== null"
        :title="t('chargeHistory.batteryEnergyGained')"
        :description="t('chargeHistory.cardDesc.batteryEnergyGained')"
      >
        <StatusCard
          icon="bolt"
          :label="t('chargeHistory.batteryEnergyGained')"
          :value="formatNumber(totalEnergy, 1)"
          unit="kWh"
        />
      </CardInfoWrap>
      <CardInfoWrap
        v-if="totalTime"
        :title="t('chargeHistory.timeCharging')"
        :description="t('chargeHistory.cardDesc.timeCharging')"
      >
        <StatusCard icon="clock" :label="t('chargeHistory.timeCharging')" :value="totalTime" />
      </CardInfoWrap>
    </div>

    <div v-if="pendingPlans.length > 0" class="card charge-history-pending">
      <h2>{{ t('chargeHistory.pendingTitle') }}</h2>
      <p class="text-muted text-sm">{{ t('chargeHistory.pendingHint') }}</p>
      <ul class="charge-history-pending__list">
        <li v-for="plan in pendingPlans" :key="plan.id">
          <div class="charge-history-pending__info">
            <strong>{{ formatPlanDate(plan) }}</strong>
            <span class="text-muted text-sm">
              <template v-if="plan.endedAt === null">
                {{ t('chargeHistory.pendingInProgress') }}
              </template>
              <template v-else>{{ formatNumber(plan.energyKwh ?? 0, 1) }} kWh</template>
              <template v-if="planLocation(plan)"> · {{ planLocation(plan) }}</template>
              <template v-if="planGps(plan)">
                · {{ t('chargeHistory.gpsCaptured', { coords: planGps(plan) }) }}</template
              >
            </span>
          </div>
          <button type="button" class="btn btn-primary btn-sm" @click="openEdit(plan)">
            {{
              plan.endedAt === null
                ? t('chargeHistory.pendingDetails')
                : t('chargeHistory.completePending')
            }}
          </button>
        </li>
      </ul>
    </div>

    <div v-if="registeredPlans.length > 0" class="charge-history-registered">
      <section class="charge-history-registered__list">
        <div class="charge-history-registered__head">
          <h2>{{ t('chargeHistory.registeredCharges') }}</h2>
          <label class="charge-history-app-filter">
            <span>{{ t('chargeHistory.filterByApp') }}</span>
            <select v-model="appFilter" class="form-control">
              <option value="all">{{ t('chargeHistory.allApps') }}</option>
              <option value="">{{ t('chargeHistory.noApp') }}</option>
              <option v-for="app in appNames" :key="app" :value="app">{{ app }}</option>
            </select>
          </label>
        </div>
        <p v-if="filteredRegisteredPlans.length === 0" class="text-muted text-sm">
          {{ t('chargeHistory.noFilteredCharges') }}
        </p>
        <ul v-else class="charge-history-plans">
          <li v-for="plan in filteredRegisteredPlans" :key="plan.id" class="charge-history-plan">
            <div class="charge-history-plan__head">
              <strong>{{ formatPlanDate(plan) }}</strong>
              <div class="charge-history-plan__actions">
                <span v-if="plan.isManual" class="charge-history-plan__tag">
                  {{ t('home.manualEntry') }}
                </span>
                <span v-if="plan.isPrivate" class="charge-history-plan__tag">
                  {{ t('chargeHistory.privatePlace') }}
                </span>
                <a
                  v-if="planMapUrl(plan)"
                  class="btn btn-secondary btn-sm"
                  :href="planMapUrl(plan)!"
                  target="_blank"
                  rel="noopener noreferrer"
                  :title="t('chargeHistory.locateOnMap')"
                  :aria-label="t('chargeHistory.locateOnMap')"
                >
                  <font-awesome-icon icon="location-dot" />
                </a>
                <button
                  v-if="plan.isManual"
                  type="button"
                  class="btn btn-secondary btn-sm"
                  :title="t('chargeHistory.editManual')"
                  @click="openEdit(plan)"
                >
                  <font-awesome-icon icon="pen-to-square" />
                  <span class="btn__label">{{ t('chargeHistory.editManual') }}</span>
                </button>
              </div>
            </div>
            <p class="text-muted text-sm">
              {{ planLocation(plan) ?? t('chargeHistory.unnamedLocation') }}
              <template v-if="planCity(plan)"> · {{ planCity(plan) }}</template>
              <template v-if="plan.appName"> · {{ plan.appName }}</template>
            </p>
            <div class="charge-history-plan__figures">
              <span>{{ formatNumber(plan.energyKwh ?? 0, 1) }} kWh</span>
              <span>{{ formatCurrency(plan.totalCost ?? 0, uiSettings.effectiveCurrency) }}</span>
              <span v-if="planPrice(plan)">{{ planPrice(plan) }}/kWh</span>
              <span v-if="plan.appEnergyKwh !== null">
                {{ t('chargeHistory.appEnergy', { energy: formatNumber(plan.appEnergyKwh, 1) }) }}
              </span>
            </div>
          </li>
        </ul>
      </section>
      <ChargeLocationsMap class="charge-history-registered__map" :plans="filteredRegisteredPlans" />
    </div>

    <ChargingAppsCard v-if="vin" :vin="vin" />

    <div v-if="loadError" class="empty-state text-danger" role="alert">
      <p>{{ errorMessage(loadError) }}</p>
      <button
        type="button"
        class="btn btn-outline-secondary btn-sm"
        :disabled="loading"
        @click="load"
      >
        {{ t('common.retry') }}
      </button>
    </div>
    <div v-else-if="loading && sessions.length === 0" class="empty-state" aria-live="polite">
      {{ t('common.loading') }}
    </div>
    <div
      v-else-if="sessions.length === 0 && registeredPlans.length === 0 && pendingPlans.length === 0"
      class="empty-state"
    >
      {{ t('chargeHistory.empty') }}
    </div>
    <div v-else-if="sessions.length > 0" class="list-detail">
      <ol class="list-detail__list charge-history-list">
        <ChargeSessionItem
          v-for="session in sessions"
          :key="session.startedAt"
          :session="session"
          :energy-context="energyContext"
          :selected="selected === session"
          @select="pick(session.startedAt)"
        />
      </ol>

      <aside
        v-if="wide && detail"
        ref="detailPanel"
        class="list-detail__panel"
        :aria-label="t('chargeHistory.session')"
      >
        <ChargeSessionDetail v-bind="detail" @retry="power.retry" />
      </aside>
    </div>

    <DetailModal :open="inDialog" :title="t('chargeHistory.session')" wide @close="closeDetail">
      <ChargeSessionDetail v-if="inDialog && detail" v-bind="detail" @retry="power.retry" />
    </DetailModal>

    <ManualChargingModal
      :open="manualChargingOpen"
      :vin="vin ?? ''"
      :plan="editingPlan"
      @close="closeManual"
      @saved="onManualSaved"
    />
  </div>
</template>
