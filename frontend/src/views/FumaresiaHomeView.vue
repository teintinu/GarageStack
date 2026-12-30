<script setup lang="ts">
import '@/assets/fumaresiaHome.css'
import { computed, onMounted, onUnmounted, ref, watch, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useVehicleStore } from '@/stores/vehicle'
import { useVehicleCommand } from '@/composables/useVehicleCommand'
import { useUnits } from '@/composables/useUnits'
import { useNow } from '@/composables/useNow'
import { useRefresh } from '@/composables/useRefresh'
import { useRelativeTime } from '@/composables/useRelativeTime'
import { useReverseGeocode } from '@/composables/useReverseGeocode'
import { useChartTheme } from '@/composables/useChartTheme'
import ManualChargingModal from '@/components/ManualChargingModal.vue'
import HomeLocationMap from '@/components/HomeLocationMap.vue'
import LiveRangeCard from '@/components/LiveRangeCard.vue'
import {
  usePwaAlertNotifications,
  type PwaAlertNotification,
} from '@/composables/usePwaAlertNotifications'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { safetyApi, type SafetyAlert } from '@/services/safetyApi'
import { chargingAppsApi, type ChargingApp } from '@/services/chargingAppsApi'
import {
  chargingPlanApi,
  type ChargingPlan,
  type ChargingPlanChargerType,
} from '@/services/chargingPlanApi'
import { chargeLimitApi } from '@/services/chargeLimitApi'
import { maintenanceApi, type MaintenanceItem } from '@/services/maintenanceApi'
import { mapApi } from '@/services/mapApi'
import { vehicleApi, type ChargeSession, type DailyStat } from '@/services/vehicleApi'
import { chargingPowerKw, homeMode, secondsLeft, type HomeMode } from '@/utils/homeMode'
import { RANGE_MODEL, auxPowerKw, rangeCalibration, rangeEstimates } from '@/utils/rangeModel'
import { chargerTypeForPower, estimateCharging } from '@/utils/chargingCalculator'
import { formatCurrency } from '@/utils/currency'
import { formatDate, formatNumber, formatTime, numberLocale } from '@/utils/format'
import { priceStats } from '@/utils/priceStats'
import { newestFinishedCharges, newestPendingCharges } from '@/utils/chargingPlans'
import { formatDurationMs } from '@/utils/tripRows'
import { browserTimeZone, localDateKey } from '@/utils/dates'
import { parseDecimalText } from '@/utils/parseDecimal'
import { lastReportAt } from '@/utils/dataFreshness'
import type { Quantity } from '@/utils/units'
import type { ChartData, ChartOptions } from 'chart.js'
import StatsChartCard from '@/components/StatsChartCard.vue'
import { useClimateRunStore } from '@/stores/climateRun'

type HomeTab = 'car' | 'charge' | 'range' | 'care'

const { t } = useI18n()
const { relativeTime } = useRelativeTime()
const { requestPlaces, placeFor } = useReverseGeocode()
const chartTheme = useChartTheme()
const store = useVehicleStore()
const units = useUnits()
const settings = useUiSettingsStore()
const climateRun = useClimateRunStore()
const { send } = useVehicleCommand()
const { refresh: refreshCar, refreshing, canRefresh } = useRefresh()
const now = useNow(1000)

const alerts = ref<SafetyAlert[]>([])
const alertsError = ref(false)
const actionError = ref(false)
const activeTab = ref<HomeTab>('car')
const planError = ref(false)
const planApplied = ref(false)
const planTarget = ref<80 | 100>(80)
const planAutoStop = ref(true)
const chargeLimitError = ref(false)
const maxClimateError = ref(false)
const maxClimateStarting = ref(false)
const planHistory = ref<ChargingPlan[]>([])
const pendingModalPlan = ref<ChargingPlan | null>(null)
const chargeSession = ref<ChargeSession | null>(null)
const maintenance = ref<MaintenanceItem[]>([])
const dailyStats = ref<DailyStat[]>([])
const chargingApps = ref<ChargingApp[]>([])
const nearestStationPowerKw = ref<number | null>(null)

function savedText(key: string, fallback: string): string {
  try {
    return localStorage.getItem(`fumaresia:home:${key}`) ?? fallback
  } catch {
    return fallback
  }
}

function readChargeStart(vinValue: string): { key: string; kwh: number } | null {
  try {
    const raw = localStorage.getItem(`fumaresia:charge-start:${vinValue}`)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Partial<{ key: string; kwh: number }>
    if (typeof parsed.key !== 'string' || typeof parsed.kwh !== 'number') return null
    return { key: parsed.key, kwh: parsed.kwh }
  } catch {
    return null
  }
}

function saveChargeStart(vinValue: string, value: { key: string; kwh: number }) {
  try {
    localStorage.setItem(`fumaresia:charge-start:${vinValue}`, JSON.stringify(value))
  } catch {
    // Storage can be disabled; the baseline then lasts for this visit only.
  }
}

function cacheKey(vinValue: string, name: string): string {
  return `fumaresia:home-cache:${vinValue}:${name}`
}

function readCache<T>(vinValue: string, name: string): T | null {
  try {
    const raw = localStorage.getItem(cacheKey(vinValue, name))
    return raw ? (JSON.parse(raw) as T) : null
  } catch {
    return null
  }
}

function writeCache(vinValue: string, name: string, value: unknown) {
  try {
    localStorage.setItem(cacheKey(vinValue, name), JSON.stringify(value))
  } catch {
    // Storage can be disabled; the service worker's copy still answers offline.
  }
}

function loadCaches(vinValue: string) {
  const plans = readCache<ChargingPlan[]>(vinValue, 'plans')
  if (plans) planHistory.value = plans
  const items = readCache<MaintenanceItem[]>(vinValue, 'maintenance')
  if (items) maintenance.value = items
  const stats = readCache<DailyStat[]>(vinValue, 'stats')
  if (stats) dailyStats.value = stats
}

function syncChargeBaseline() {
  const car = status.value
  const vinValue = vin.value
  if (!vinValue || !car || homeMode(car) !== 'charging' || !batteryEnergy.value) return
  const key = car.chargingLastStartAt ?? 'sem-inicio'
  if (chargeStart.value?.key === key) return
  const stored = readChargeStart(vinValue)
  if (stored && stored.key === key) {
    chargeStart.value = stored
    return
  }
  const baseline = { key, kwh: batteryEnergy.value.current }
  chargeStart.value = baseline
  saveChargeStart(vinValue, baseline)
}

const activationFeeText = ref(savedText('activationFee', '0'))
const pricePerKwhText = ref(savedText('pricePerKwh', '0'))
const idlePriceText = ref(savedText('idlePrice', '0'))
const graceMinutesText = ref(savedText('graceMinutes', '15'))

function persistText(key: string, field: Ref<string>) {
  watch(field, (value) => {
    try {
      localStorage.setItem(`fumaresia:home:${key}`, value)
    } catch {
      // Storage can be disabled; the field still works for this visit.
    }
  })
}
persistText('activationFee', activationFeeText)
persistText('pricePerKwh', pricePerKwhText)
persistText('idlePrice', idlePriceText)
persistText('graceMinutes', graceMinutesText)

const status = computed(() => store.currentStatus)
const vin = computed(() => store.activeVin)
const mode = computed<HomeMode | null>(() => (status.value ? homeMode(status.value) : null))
const modeTitle = computed(() => (mode.value ? t(`home.modes.${mode.value}`) : ''))
// The server only accepts the maximum refresh while the car reports itself parked.
const canMaxClimate = computed(
  () => status.value?.engineRunning === false && (status.value.speed ?? 0) < 1,
)
const maxClimateRun = computed(() => {
  const run = climateRun.active
  return run && Date.parse(run.until) > now.value ? run : null
})
const modeIcon = computed(() => {
  switch (mode.value) {
    case 'charging':
      return 'bolt'
    case 'driving':
      return 'road'
    case 'plugged':
      return 'plug-circle-bolt'
    default:
      return 'car-side'
  }
})
const power = computed(() => (status.value ? chargingPowerKw(status.value) : null))
const effectivePowerKw = computed(
  () =>
    power.value ?? (status.value?.chargerConnected === true ? nearestStationPowerKw.value : null),
)
const chargerType = computed<ChargingPlanChargerType>(() =>
  chargerTypeForPower(effectivePowerKw.value ?? 0),
)
const auxKw = computed(() => (status.value ? auxPowerKw(status.value) : 0.45))
const calibration = computed(() => rangeCalibration(dailyStats.value, auxKw.value))
const estimates = computed(() =>
  status.value
    ? rangeEstimates(status.value.evSocPercent ?? 0, auxKw.value, calibration.value.factor)
    : [],
)
const recommendedPressure = computed(() => units.value.format('pressure', 2.5) ?? '')
const batteryEnergy = computed(() => {
  const car = status.value
  if (!car) return null
  const capacity = car.hvTotalCapacityKwh ?? RANGE_MODEL.usableBatteryKwh
  if (!(capacity > 0)) return null
  const current = car.hvSocKwh ?? ((car.evSocPercent ?? 0) / 100) * capacity
  return {
    current,
    capacity,
    to80: Math.max(0, capacity * 0.8 - current),
    to100: Math.max(0, capacity - current),
  }
})
const chargeStart = ref<{ key: string; kwh: number } | null>(null)
const chargedEnergyKwh = computed(() => {
  const car = status.value
  if (!car || homeMode(car) !== 'charging' || !batteryEnergy.value) return 0
  const session = chargeSession.value
  if (session && session.endedAt === null) {
    if (session.batteryEnergyGainedKwh !== null) return Math.max(0, session.batteryEnergyGainedKwh)
    const startKwh =
      session.startBatteryKwh ??
      (session.startSocPercent !== null
        ? (session.startSocPercent / 100) * batteryEnergy.value.capacity
        : null)
    if (startKwh !== null) return Math.max(0, batteryEnergy.value.current - startKwh)
  }
  const start = chargeStart.value
  return start ? Math.max(0, batteryEnergy.value.current - start.kwh) : 0
})
const chargeStartSocPercent = computed(() => {
  const session = chargeSession.value
  if (session && session.endedAt === null && session.startSocPercent !== null)
    return session.startSocPercent
  const capacity = batteryEnergy.value?.capacity
  if (capacity && chargeStart.value) {
    return Math.min(100, Math.max(0, (chargeStart.value.kwh / capacity) * 100))
  }
  return null
})
const canRegister = computed(() => mode.value === 'charging' && chargedEnergyKwh.value > 0.1)
const appsWithCredit = computed(() => chargingApps.value.filter((app) => app.credit > 0))
const chargingPowerLabel = computed(() => {
  const car = status.value
  if (!car) return ''
  if (power.value !== null) return kilowatts(power.value)
  if (car.chargerConnected !== true) return t('home.notConnected')
  if (nearestStationPowerKw.value !== null) return kilowatts(nearestStationPowerKw.value, true)
  return t('home.connecting')
})
const timeEstimateLabel = computed(() =>
  effectivePowerKw.value === null
    ? t('home.timeUndefined')
    : formatDurationMs(chargingEstimate.value.timeMinutes * 60_000, t),
)
const chargingEstimate = computed(() =>
  estimateCharging(status.value?.evSocPercent ?? 0, {
    activationFee: toNumber(activationFeeText.value),
    pricePerKwh: toNumber(pricePerKwhText.value),
    idlePricePerMinute: toNumber(idlePriceText.value),
    graceMinutes: toNumber(graceMinutesText.value, 15),
    targetSocPercent: planTarget.value,
    powerKw: effectivePowerKw.value ?? 0.1,
  }),
)
const finishedPlans = computed(() => newestFinishedCharges(planHistory.value))
const pendingPlans = computed(() => newestPendingCharges(planHistory.value))
const displayedPlans = computed(() => finishedPlans.value.slice(0, 8))
const totalSpent = computed(() =>
  finishedPlans.value.reduce((sum, plan) => sum + (plan.totalCost ?? 0), 0),
)
const averageCostPerKwh = computed(() => {
  let energy = 0
  let cost = 0
  for (const plan of finishedPlans.value) {
    if (plan.totalCost === null || plan.totalCost <= 0 || (plan.energyKwh ?? 0) <= 0.001) continue
    energy += plan.energyKwh ?? 0
    cost += plan.totalCost
  }
  return energy > 0 ? cost / energy : null
})
const priceHistoryStats = computed(() => {
  const prices: number[] = []
  for (const plan of finishedPlans.value) {
    const energy = plan.energyKwh ?? 0
    if (plan.totalCost === null || plan.totalCost <= 0 || energy <= 0.001) continue
    const price = plan.totalCost / energy
    if (Number.isFinite(price) && price > 0) prices.push(price)
  }
  return priceStats(prices)
})
const priceHistogramChart = computed(() => {
  const stats = priceHistoryStats.value
  if (!stats) return null
  const { text, grid } = chartTheme.value
  const axis = { grid: { color: grid }, border: { color: grid } }
  const data: ChartData<'bar'> = {
    labels: stats.buckets.map(
      (bucket) => `${formatNumber(bucket.low, 2)} - ${formatNumber(bucket.high, 2)}`,
    ),
    datasets: [
      {
        label: t('home.priceHistoryTitle'),
        data: stats.buckets.map((bucket) => bucket.count),
        backgroundColor: 'rgba(59,130,246,0.85)',
        borderColor: '#3b82f6',
        borderWidth: 1,
        borderRadius: 4,
      },
    ],
  }
  const options: ChartOptions<'bar'> = {
    locale: numberLocale(),
    responsive: true,
    maintainAspectRatio: false,
    animation: false,
    plugins: { legend: { display: false } },
    scales: {
      x: {
        ...axis,
        ticks: { color: text, maxRotation: 45, autoSkip: false, font: { size: 10 } },
      },
      y: {
        ...axis,
        beginAtZero: true,
        ticks: { color: text, precision: 0 },
        title: { display: true, text: t('home.priceHistoryCount'), color: text },
      },
    },
  }
  return { data, options }
})
const reportAt = computed(() => (status.value ? lastReportAt(status.value) : null))
const ageMinutes = computed(() => {
  const at = reportAt.value
  return at ? (now.value - at.getTime()) / 60000 : Number.POSITIVE_INFINITY
})
const freshnessClass = computed(() => {
  if (ageMinutes.value > 5) return 'home-refresh--stale'
  if (ageMinutes.value > 1) return 'home-refresh--aging'
  return 'home-refresh--fresh'
})
const staleLabel = computed(() => {
  void now.value
  const at = reportAt.value
  return at && ageMinutes.value > 5 ? t('home.staleBar', { time: relativeTime(at) }) : ''
})
interface CarIssue {
  id: string
  text: string
}
const carIssues = computed<CarIssue[]>(() => {
  const car = status.value
  if (!car) return []
  const issues: CarIssue[] = []
  const somethingOpen =
    car.driverDoorOpen === true ||
    car.passengerDoorOpen === true ||
    car.rearLeftDoorOpen === true ||
    car.rearRightDoorOpen === true ||
    car.trunkOpen === true ||
    car.bonnetOpen === true ||
    car.driverWindowOpen === true ||
    car.passengerWindowOpen === true ||
    car.rearLeftWindowOpen === true ||
    car.rearRightWindowOpen === true
  if (somethingOpen) issues.push({ id: 'open', text: t('home.issueOpen') })
  const pressures = [
    car.tyrePressureFrontLeft,
    car.tyrePressureFrontRight,
    car.tyrePressureRearLeft,
    car.tyrePressureRearRight,
  ].filter((value): value is number => value !== null)
  // The car warns below about 2.2 bar; the owner wants the issue at 32 psi or less (2.206 bar).
  if (pressures.some((value) => value <= 2.2063)) {
    issues.push({
      id: 'tyres',
      text: t('home.issueTyres', { pressure: recommendedPressure.value }),
    })
  }
  if (car.batteryVoltage !== null && car.batteryVoltage < 12)
    issues.push({
      id: 'battery12v',
      text: t('home.issueBattery12v', { voltage: voltage(car.batteryVoltage) }),
    })
  return issues
})
const pwaNotifications = computed<PwaAlertNotification[]>(() => [
  ...alerts.value.map((alert) => ({
    key: `alert:${alert.id}`,
    tag: `safety-${alert.kind}`,
    title: alert.title,
    body: alert.message,
  })),
  ...carIssues.value.map((issue) => ({
    key: `issue:${issue.id}`,
    tag: `issue-${issue.id}`,
    title: t('home.issuesTitle'),
    body: issue.text,
  })),
])
usePwaAlertNotifications(() => pwaNotifications.value)
const tabs = computed(() => [
  { id: 'car' as const, icon: 'car-side', label: t('home.tabs.car') },
  { id: 'charge' as const, icon: 'bolt', label: t('home.tabs.charge') },
  { id: 'range' as const, icon: 'gauge-high', label: t('home.tabs.range') },
  { id: 'care' as const, icon: 'screwdriver-wrench', label: t('home.tabs.care') },
])

let alertsTimer: ReturnType<typeof setInterval> | null = null
let statusTimer: ReturnType<typeof setInterval> | null = null
let slowTimer: ReturnType<typeof setInterval> | null = null
let alertsRequest = 0
let lastAutoRefreshAt = 0

async function fetchAlerts() {
  if (!vin.value) return
  const request = ++alertsRequest
  try {
    const answer = await safetyApi.list(vin.value)
    if (request !== alertsRequest) return
    alerts.value = answer
    alertsError.value = false
  } catch {
    if (request === alertsRequest) alertsError.value = true
  }
}

async function fetchStatus() {
  if (!vin.value) return
  try {
    await store.fetchStatus(vin.value)
    maybeFetchStationPower()
  } catch {
    // The store keeps the last known state on screen when the server cannot be reached.
  }
}

function distanceKm(lat1: number, lon1: number, lat2: number, lon2: number): number {
  const toRad = (degrees: number) => (degrees * Math.PI) / 180
  const dLat = toRad(lat2 - lat1)
  const dLon = toRad(lon2 - lon1)
  const a =
    Math.sin(dLat / 2) ** 2 +
    Math.cos(toRad(lat1)) * Math.cos(toRad(lat2)) * Math.sin(dLon / 2) ** 2
  return 6371 * 2 * Math.asin(Math.sqrt(a))
}

let lastStationLookupAt = 0
let stationLookupInFlight = false

async function fetchNearestStationPower(lat: number, lon: number) {
  try {
    const stations = await mapApi.chargingStations(lat, lon, 5, 0, 0)
    const nearest = stations
      .map((station) => ({
        distance: distanceKm(lat, lon, station.latitude, station.longitude),
        power: Math.max(0, ...station.connectors.map((connector) => connector.powerKw ?? 0)),
      }))
      .filter((item) => item.power > 0)
      .sort((a, b) => a.distance - b.distance)[0]
    nearestStationPowerKw.value = nearest?.power ?? null
  } catch {
    nearestStationPowerKw.value = null
  }
}

function maybeFetchStationPower() {
  const car = status.value
  if (!car || car.chargerConnected !== true || power.value !== null) {
    nearestStationPowerKw.value = null
    return
  }
  if (car.latitude === null || car.longitude === null || stationLookupInFlight) return
  if (Date.now() - lastStationLookupAt < 60_000) return
  lastStationLookupAt = Date.now()
  stationLookupInFlight = true
  void fetchNearestStationPower(car.latitude, car.longitude).finally(() => {
    stationLookupInFlight = false
  })
}

async function fetchChargeSession() {
  if (!vin.value) return
  const to = new Date()
  const from = new Date(to.getTime() - 24 * 3600 * 1000)
  try {
    const sessions = await vehicleApi.chargeSessions(
      vin.value,
      from.toISOString(),
      to.toISOString(),
    )
    const ongoing = sessions
      .filter((session) => session.endedAt === null)
      .sort((a, b) => Date.parse(b.startedAt) - Date.parse(a.startedAt))[0]
    chargeSession.value = ongoing ?? null
  } catch {
    // Keeps the previous session; the local baseline still follows the charge.
  }
}

async function fetchPlans() {
  if (!vin.value) return
  try {
    planHistory.value = await chargingPlanApi.list(vin.value, 50)
    writeCache(vin.value, 'plans', planHistory.value)
  } catch {
    // Keeps the previous history; the alert and command messages carry the errors that matter.
  }
}

async function fetchChargeLimit() {
  if (!vin.value) return
  const car = vin.value
  try {
    const limit = await chargeLimitApi.get(car)
    if (vin.value !== car) return
    planTarget.value = limit.targetSocPercent >= 100 ? 100 : 80
    planAutoStop.value = limit.autoStop
    chargeLimitError.value = false
  } catch {
    // Keeps the last known limit; the user sees the save error if they try to change it.
  }
}

async function saveChargeLimit() {
  if (!vin.value) return
  const car = vin.value
  const target = planTarget.value
  const autoStop = planAutoStop.value
  try {
    const saved = await chargeLimitApi.save(car, {
      targetSocPercent: target,
      autoStop,
    })
    if (vin.value !== car) return
    if (planTarget.value === target && planAutoStop.value === autoStop) {
      planTarget.value = saved.targetSocPercent >= 100 ? 100 : 80
      planAutoStop.value = saved.autoStop
    }
    chargeLimitError.value = false
  } catch {
    chargeLimitError.value = true
  }
}

async function fetchMaintenance() {
  if (!vin.value) return
  try {
    maintenance.value = await maintenanceApi.list(vin.value)
    writeCache(vin.value, 'maintenance', maintenance.value)
  } catch {
    // Keeps the previous items.
  }
}

async function fetchChargingApps() {
  if (!vin.value) return
  try {
    chargingApps.value = await chargingAppsApi.list(vin.value)
  } catch {
    // Keeps the previous balances.
  }
}

async function fetchStats() {
  if (!vin.value) return
  const today = new Date()
  const from = new Date(today.getFullYear(), today.getMonth(), today.getDate() - 89)
  try {
    dailyStats.value = await vehicleApi.dailyStats(
      vin.value,
      localDateKey(from),
      localDateKey(today),
      browserTimeZone(),
    )
    writeCache(vin.value, 'stats', dailyStats.value)
  } catch {
    // Keeps the previous stats.
  }
}

async function load() {
  try {
    await store.fetchVehicles()
  } catch {
    // Opening without the server still shows the state this browser saved.
  }
  if (!vin.value) return
  loadCaches(vin.value)
  await fetchStatus()
  syncChargeBaseline()
  await Promise.all([
    fetchAlerts(),
    fetchPlans(),
    fetchChargeLimit(),
    fetchMaintenance(),
    fetchStats(),
    fetchChargeSession(),
    fetchChargingApps(),
    vin.value ? climateRun.fetchRun(vin.value) : Promise.resolve(),
  ])
  maybeAutoRefresh()
}

function maybeAutoRefresh() {
  if (typeof document !== 'undefined' && document.visibilityState === 'hidden') return
  if (ageMinutes.value <= 5 || !canRefresh.value || refreshing.value) return
  if (Date.now() - lastAutoRefreshAt < 120_000) return
  lastAutoRefreshAt = Date.now()
  refreshCar()
}

onMounted(() => {
  void load()
  alertsTimer = setInterval(() => void fetchAlerts(), 3000)
  statusTimer = setInterval(async () => {
    if (typeof document !== 'undefined' && document.visibilityState === 'hidden') return
    await fetchStatus()
    maybeAutoRefresh()
  }, 10_000)
  slowTimer = setInterval(() => {
    void fetchPlans()
    void fetchChargeLimit()
    void fetchMaintenance()
    void fetchStats()
    if (mode.value === 'charging') void fetchChargeSession()
    void fetchChargingApps()
  }, 60_000)
})

onUnmounted(() => {
  if (alertsTimer) clearInterval(alertsTimer)
  if (statusTimer) clearInterval(statusTimer)
  if (slowTimer) clearInterval(slowTimer)
})

watch(
  () =>
    finishedPlans.value.map(
      (plan) =>
        `${plan.id}:${plan.gpsLatitude ?? plan.latitude}:${plan.gpsLongitude ?? plan.longitude}:${plan.city}`,
    ),
  () => {
    requestPlaces(
      finishedPlans.value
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

watch(vin, () => {
  if (vin.value) loadCaches(vin.value)
  void fetchAlerts()
  void fetchStatus()
  void fetchPlans()
  void fetchChargeLimit()
  void fetchMaintenance()
  void fetchStats()
  void fetchChargingApps()
  if (vin.value) void climateRun.fetchRun(vin.value)
})

watch(
  [
    power,
    () => status.value?.chargerConnected,
    () => status.value?.latitude,
    () => status.value?.longitude,
  ],
  () => maybeFetchStationPower(),
)

watch(mode, (current, previous) => {
  if (current === 'charging' && previous !== 'charging') {
    void fetchChargeSession()
    syncChargeBaseline()
  }
})

watch(
  [() => status.value?.chargingLastStartAt, () => batteryEnergy.value?.current ?? null],
  () => syncChargeBaseline(),
  { immediate: true },
)

function toNumber(text: string, fallback = 0): number {
  return parseDecimalText(text, fallback)
}

function currentPowerKw(): number {
  return effectivePowerKw.value ?? 0
}

function secondsFor(alert: SafetyAlert): number {
  return secondsLeft(alert.deadlineAt, now.value) ?? Math.max(0, Math.round(alert.secondsLeft ?? 0))
}

function formatPercent(value: number | null, decimals = 0): string {
  return value === null ? t('home.unknown') : `${formatNumber(value, decimals)}%`
}

function openPending(plan: ChargingPlan) {
  pendingModalPlan.value = plan
}

function pendingActionLabel(plan: ChargingPlan): string {
  if (plan.endedAt !== null) return t('home.completePending')
  return plan.isPrivate || plan.locationName?.trim() || plan.appName?.trim()
    ? t('home.pendingReview')
    : t('home.pendingDetails')
}

function closePending() {
  pendingModalPlan.value = null
}

function onPendingSaved() {
  pendingModalPlan.value = null
  void fetchPlans()
}

function formatPlanDate(plan: ChargingPlan): string {
  return formatDate(
    plan.startedAt,
    plan.isManual
      ? { day: 'numeric', month: 'short', timeZone: 'UTC' }
      : { day: 'numeric', month: 'short' },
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

function planCity(plan: ChargingPlan): string | null {
  if (plan.city) return plan.city
  const latitude = plan.gpsLatitude ?? plan.latitude
  const longitude = plan.gpsLongitude ?? plan.longitude
  if (latitude === null || longitude === null) return null
  return placeFor(latitude, longitude, 'city')?.city ?? null
}

function measure(quantity: Quantity, value: number | null): string {
  return units.value.format(quantity, value) ?? t('home.unknown')
}

function consumption(value: number): string {
  return units.value.format('energyPerDistance', value * 10) ?? t('home.unknown')
}

function voltage(value: number | null): string {
  return value === null ? t('home.unknown') : `${formatNumber(value, 1)} V`
}

function kilowatts(value: number | null, estimated = false): string {
  return value === null ? t('home.unknown') : `${estimated ? '~' : ''}${formatNumber(value, 1)} kW`
}

function kilowattHours(value: number, decimals = 1): string {
  return `${formatNumber(value, decimals)} ${t('common.kwh')}`
}

function roundedEnergy(value: number, direction: 'up' | 'down'): string {
  const scaled = value * 10
  const rounded =
    direction === 'up' ? Math.ceil(scaled - 1e-9) / 10 : Math.floor(scaled + 1e-9) / 10
  return kilowattHours(Math.max(0, rounded))
}

function kilowattHoursUp(value: number): string {
  return roundedEnergy(value, 'up')
}

function kilowattHoursDown(value: number): string {
  return roundedEnergy(value, 'down')
}

function formatMoney(value: number): string {
  return formatCurrency(value, settings.effectiveCurrency)
}

function formatCostPer100Km(consumptionKwhPer100Km: number): string {
  const costPerKwh = averageCostPerKwh.value ?? 1
  return formatMoney(consumptionKwhPer100Km * costPerKwh)
}

function yesNo(value: boolean | null): string {
  if (value === null) return t('home.unknown')
  return value ? t('home.yes') : t('home.no')
}

function dueLabel(value: string): string {
  switch (value) {
    case 'overdue':
      return t('home.dueOverdue')
    case 'dueSoon':
      return t('home.dueSoon')
    case 'ok':
      return t('home.dueOk')
    default:
      return t('home.dueUnknown')
  }
}

function selectTarget(value: 80 | 100) {
  planTarget.value = value
  if (value === 100) planAutoStop.value = false
  void saveChargeLimit()
}

async function runCommand(command: string, value: string) {
  if (!vin.value) return
  actionError.value = false
  const sent = await send(vin.value, command, value)
  if (!sent) actionError.value = true
}

async function lockNow() {
  await runCommand('lock', 'True')
}

async function stopCharging() {
  await runCommand('charging', 'false')
}

async function startMaxClimate() {
  if (!vin.value || maxClimateStarting.value) return
  maxClimateError.value = false
  maxClimateStarting.value = true
  try {
    const started = await climateRun.startMax(vin.value)
    if (!started) maxClimateError.value = true
  } finally {
    maxClimateStarting.value = false
  }
}

async function stopClimate() {
  maxClimateError.value = false
  await runCommand('climate', 'off')
}

async function cancelAlert(alert: SafetyAlert) {
  if (!vin.value) return
  alerts.value = alerts.value.filter((item) => item.id !== alert.id)
  try {
    await safetyApi.cancel(vin.value, alert.id)
  } catch {
    actionError.value = true
  }
}

async function turnOffHeatingNow() {
  for (const [command, value] of [
    ['seat-left', '0'],
    ['seat-right', '0'],
    ['steering-wheel-heating', 'false'],
  ] as const) {
    await runCommand(command, value)
  }
}

async function turnOffHeating(alert: SafetyAlert) {
  await cancelAlert(alert)
  await turnOffHeatingNow()
}

async function applyPlan() {
  if (!vin.value || !canRegister.value) return
  planError.value = false
  planApplied.value = false
  try {
    const applied = await chargingPlanApi.apply(vin.value, {
      targetSocPercent: planTarget.value,
      autoStop: planTarget.value === 100 ? false : planAutoStop.value,
      chargerType: chargerType.value,
      activationFee: toNumber(activationFeeText.value),
      pricePerKwh: toNumber(pricePerKwhText.value),
      idlePricePerMinute: toNumber(idlePriceText.value),
      idleGraceMinutes: Math.round(toNumber(graceMinutesText.value, 15)),
      startPowerKw: currentPowerKw(),
      startSocPercent: chargeStartSocPercent.value,
    })
    planApplied.value = true
    await fetchPlans()
    if (applied.isPending) pendingModalPlan.value = applied
  } catch {
    planError.value = true
  }
}
</script>

<template>
  <div class="home-view">
    <div v-if="staleLabel" class="home-stale-bar" role="alert">
      <font-awesome-icon icon="triangle-exclamation" aria-hidden="true" />
      <span>{{ staleLabel }}</span>
    </div>
    <section v-if="alerts.length > 0" class="home-alerts" aria-live="polite">
      <h2 class="home-alerts__title">{{ t('home.alerts') }}</h2>
      <article v-for="alert in alerts" :key="alert.id" class="home-alert">
        <div class="home-alert__text">
          <h3>{{ alert.title }}</h3>
          <p>{{ alert.message }}</p>
        </div>
        <div v-if="alert.autoAction" class="home-alert__countdown">
          {{ t('home.alertSeconds', { seconds: secondsFor(alert) }) }}
        </div>
        <div class="home-alert__actions">
          <template v-if="alert.kind === 'heating'">
            <button
              type="button"
              class="btn btn-primary"
              :disabled="store.anySending"
              @click="turnOffHeating(alert)"
            >
              <font-awesome-icon icon="temperature-arrow-up" />
              {{ t('home.turnOffHeating') }}
            </button>
            <button
              type="button"
              class="btn btn-secondary"
              :disabled="store.anySending"
              @click="cancelAlert(alert)"
            >
              {{ t('home.keepHeating') }}
            </button>
          </template>
          <template v-else-if="alert.kind === 'unlocked'">
            <button
              type="button"
              class="btn btn-primary"
              :disabled="store.anySending"
              @click="lockNow"
            >
              <font-awesome-icon icon="lock" />
              {{ t('home.lockNow') }}
            </button>
            <button
              type="button"
              class="btn btn-secondary"
              :disabled="store.anySending"
              @click="cancelAlert(alert)"
            >
              {{ t('home.keepUnlocked') }}
            </button>
          </template>
          <button
            v-else
            type="button"
            class="btn btn-secondary"
            :disabled="store.anySending"
            @click="cancelAlert(alert)"
          >
            {{ t('home.dismiss') }}
          </button>
        </div>
      </article>
    </section>
    <p v-if="alertsError" class="home-error">{{ t('home.alertsLoadError') }}</p>

    <header class="home-header">
      <div class="home-header__title">
        <font-awesome-icon :icon="modeIcon" />
        <h1>{{ t('home.title') }}</h1>
        <span v-if="mode" class="home-mode-pill">{{ modeTitle }}</span>
      </div>
      <button
        type="button"
        class="home-refresh"
        :class="freshnessClass"
        :disabled="!canRefresh || refreshing"
        :aria-label="t('control.refresh')"
        :title="t('control.refresh')"
        @click="refreshCar"
      >
        <font-awesome-icon icon="rotate" :spin="refreshing" />
      </button>
    </header>
    <p v-if="actionError" class="home-error">{{ t('home.actionError') }}</p>

    <p v-if="!status" class="home-empty">{{ t('common.loading') }}</p>
    <template v-else>
      <section v-if="activeTab === 'car'" class="home-tab">
        <LiveRangeCard
          v-if="mode === 'driving'"
          :vin="vin"
          :aux-kw="auxKw"
          :calibration-factor="calibration.factor"
          :refresh-key="status?.recordedAt ?? null"
        />
        <div class="card home-summary">
          <div class="home-summary__top">
            <span class="home-summary__range">
              {{ t('home.range') }}: {{ measure('distance', status.electricRangeKm) }}
            </span>
            <strong class="home-soc">{{ formatPercent(status.evSocPercent, 0) }}</strong>
          </div>
          <div v-if="batteryEnergy" class="home-battery-line">
            <div>
              <strong>{{ kilowattHoursDown(batteryEnergy.current) }}</strong>
              <span>{{ t('home.batteryNow') }}</span>
            </div>
            <div>
              <strong>{{ kilowattHoursUp(batteryEnergy.to80) }}</strong>
              <span>{{ t('home.batteryTo80') }}</span>
            </div>
            <div>
              <strong>{{ kilowattHoursUp(batteryEnergy.to100) }}</strong>
              <span>{{ t('home.batteryTo100') }}</span>
            </div>
          </div>
          <progress
            class="home-progress"
            :value="status.evSocPercent ?? 0"
            max="100"
            :aria-label="t('home.soc')"
          />
        </div>

        <HomeLocationMap />

        <section v-if="canMaxClimate" class="card home-climate">
          <h2>{{ t('home.maxClimateTitle') }}</h2>
          <p class="home-note">{{ t('home.maxClimateHint') }}</p>
          <p v-if="maxClimateRun" class="home-note">
            {{ t('home.maxClimateActive', { time: formatTime(maxClimateRun.until) }) }}
          </p>
          <div class="home-actions">
            <button
              type="button"
              class="btn btn-primary"
              :disabled="maxClimateStarting || store.anySending"
              @click="startMaxClimate"
            >
              <font-awesome-icon icon="snowflake" />
              {{ maxClimateStarting ? t('control.pending') : t('home.maxClimateStart') }}
            </button>
            <button
              v-if="maxClimateRun"
              type="button"
              class="btn btn-secondary"
              :disabled="store.anySending"
              @click="stopClimate"
            >
              {{ t('home.maxClimateStop') }}
            </button>
          </div>
          <p v-if="maxClimateError" class="home-error">{{ t('home.maxClimateError') }}</p>
        </section>

        <section v-if="carIssues.length > 0" class="card home-issues">
          <h2>{{ t('home.issuesTitle') }}</h2>
          <ul class="home-issue-list">
            <li v-for="issue in carIssues" :key="issue.id" class="home-issue">
              <span>{{ issue.text }}</span>
            </li>
          </ul>
        </section>

        <div v-if="mode === 'charging'" class="home-actions">
          <button
            type="button"
            class="btn btn-danger"
            :disabled="store.anySending"
            @click="stopCharging"
          >
            <font-awesome-icon icon="plug" />
            {{ t('home.stopCharging') }}
          </button>
        </div>
      </section>

      <section v-else-if="activeTab === 'charge'" class="home-tab">
        <div class="card home-summary">
          <div class="home-summary__top">
            <span class="home-summary__range">
              {{ t('home.range') }}: {{ measure('distance', status.electricRangeKm) }}
            </span>
            <strong class="home-soc">{{ formatPercent(status.evSocPercent, 0) }}</strong>
          </div>
          <div v-if="batteryEnergy" class="home-battery-line">
            <div>
              <strong>{{ kilowattHoursDown(batteryEnergy.current) }}</strong>
              <span>{{ t('home.batteryNow') }}</span>
            </div>
            <div>
              <strong>{{ kilowattHoursUp(batteryEnergy.to80) }}</strong>
              <span>{{ t('home.batteryTo80') }}</span>
            </div>
            <div>
              <strong>{{ kilowattHoursUp(batteryEnergy.to100) }}</strong>
              <span>{{ t('home.batteryTo100') }}</span>
            </div>
          </div>
          <progress
            class="home-progress"
            :value="status.evSocPercent ?? 0"
            max="100"
            :aria-label="t('home.soc')"
          />
          <div class="home-grid home-grid--2">
            <div class="home-stat">
              <span>{{ t('home.chargingPower') }}</span>
              <strong>{{ chargingPowerLabel }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.connector') }}</span>
              <strong>{{ yesNo(status.chargerConnected) }}</strong>
            </div>
          </div>
        </div>

        <section class="card home-pending">
          <h2>{{ t('home.placeAppTitle') }}</h2>
          <p v-if="pendingPlans.length === 0" class="home-note">
            {{ t('home.placeAppEmpty') }}
          </p>
          <p v-else class="home-note">{{ t('home.pendingHint') }}</p>
          <ul v-if="pendingPlans.length > 0" class="home-pending__list">
            <li v-for="plan in pendingPlans" :key="plan.id">
              <div class="home-pending__info">
                <strong>{{ formatPlanDate(plan) }}</strong>
                <span class="text-muted text-xs">
                  <template v-if="plan.endedAt === null">{{
                    t('home.pendingInProgress')
                  }}</template>
                  <template v-else>{{ kilowattHours(plan.energyKwh ?? 0) }}</template>
                  <template v-if="planLocation(plan)"> · {{ planLocation(plan) }}</template>
                </span>
              </div>
              <button type="button" class="btn btn-primary btn-sm" @click="openPending(plan)">
                {{ pendingActionLabel(plan) }}
              </button>
            </li>
          </ul>
        </section>

        <section class="card home-mode">
          <h2>{{ t('home.tariffs') }}</h2>
          <div class="home-fields">
            <label>
              <span>{{ t('home.activationFee') }}</span>
              <input v-model="activationFeeText" type="text" inputmode="decimal" />
            </label>
            <label>
              <span>{{ t('home.pricePerKwh') }}</span>
              <input v-model="pricePerKwhText" type="text" inputmode="decimal" />
            </label>
            <label>
              <span>{{ t('home.idlePrice') }}</span>
              <input v-model="idlePriceText" type="text" inputmode="decimal" />
            </label>
            <label>
              <span>{{ t('home.graceMinutes') }}</span>
              <input v-model="graceMinutesText" type="text" inputmode="numeric" />
            </label>
          </div>
        </section>

        <section class="card home-forecast">
          <h2>{{ t('home.forecastTitle', { target: planTarget }) }}</h2>
          <div class="home-plan__row">
            <span class="home-plan__label">{{ t('home.target') }}</span>
            <div class="home-plan__targets">
              <button
                type="button"
                class="btn"
                :class="planTarget === 80 ? 'btn-primary' : 'btn-secondary'"
                :aria-pressed="planTarget === 80"
                @click="selectTarget(80)"
              >
                {{ t('home.target80') }}
              </button>
              <button
                type="button"
                class="btn"
                :class="planTarget === 100 ? 'btn-primary' : 'btn-secondary'"
                :aria-pressed="planTarget === 100"
                @click="selectTarget(100)"
              >
                {{ t('home.target100') }}
              </button>
            </div>
            <label v-if="planTarget < 100" class="home-plan__toggle">
              <input v-model="planAutoStop" type="checkbox" @change="saveChargeLimit" />
              <span>{{ t('home.autoStop', { target: planTarget }) }}</span>
            </label>
            <span v-else class="home-plan__toggle home-plan__toggle--note">
              {{ t('home.autoStopAt100Note') }}
            </span>
          </div>
          <div class="home-grid home-grid--2">
            <div class="home-stat">
              <span>{{ t('home.energyNeeded') }}</span>
              <strong>{{ kilowattHoursUp(chargingEstimate.energyNeededKwh) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.timeEstimate') }}</span>
              <strong>{{ timeEstimateLabel }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.activationFee') }}</span>
              <strong>{{ formatMoney(toNumber(activationFeeText)) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.energyCost') }}</span>
              <strong>{{ formatMoney(chargingEstimate.energyCost) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.totalForecast') }}</span>
              <strong>{{ formatMoney(chargingEstimate.totalCost) }}</strong>
            </div>
          </div>
          <p v-if="mode === 'charging'" class="home-note">
            {{ t('home.chargedEnergy', { energy: kilowattHours(chargedEnergyKwh) }) }}
          </p>
          <div class="home-actions">
            <button
              type="button"
              class="btn btn-primary"
              :disabled="!canRegister || store.anySending"
              @click="applyPlan"
            >
              {{ t('home.applyPlan') }}
            </button>
            <button
              v-if="mode === 'charging'"
              type="button"
              class="btn btn-danger"
              :disabled="store.anySending"
              @click="stopCharging"
            >
              <font-awesome-icon icon="plug" />
              {{ t('home.stopCharging') }}
            </button>
          </div>
          <p v-if="planApplied" class="home-success">{{ t('home.planApplied') }}</p>
          <p v-if="planError" class="home-error">{{ t('home.planError') }}</p>
          <p v-if="chargeLimitError" class="home-error">{{ t('home.chargeLimitError') }}</p>
        </section>

        <div v-if="priceHistoryStats" class="card home-price-stats">
          <div>
            <span>{{ t('home.priceMin') }}</span>
            <strong>{{ formatMoney(priceHistoryStats.min) }}</strong>
          </div>
          <div>
            <span>{{ t('home.priceMedian') }}</span>
            <strong>{{ formatMoney(priceHistoryStats.median) }}</strong>
          </div>
          <div>
            <span>{{ t('home.priceMax') }}</span>
            <strong>{{ formatMoney(priceHistoryStats.max) }}</strong>
          </div>
        </div>

        <section v-if="appsWithCredit.length > 0" class="card home-credits">
          <h2>{{ t('home.appCreditsTitle') }}</h2>
          <ul class="home-credits__list">
            <li v-for="app in appsWithCredit" :key="app.id">
              <span>{{ app.name }}</span>
              <strong>{{ formatMoney(app.credit) }}</strong>
            </li>
          </ul>
        </section>

        <StatsChartCard
          v-if="priceHistogramChart"
          class="home-price-chart"
          :title="t('home.priceHistoryTitle')"
          icon="chart-line"
          type="bar"
          :data="priceHistogramChart.data"
          :options="priceHistogramChart.options"
          :show-info="false"
        />
        <section v-else class="card">
          <h2>{{ t('home.priceHistoryTitle') }}</h2>
          <p class="home-note">{{ t('home.priceHistoryEmpty') }}</p>
        </section>

        <section v-if="finishedPlans.length > 0" class="card">
          <h2>{{ t('home.history') }}</h2>
          <p class="home-note">
            {{
              t('home.totalSpent', { amount: formatMoney(totalSpent), count: finishedPlans.length })
            }}
          </p>
          <ul class="home-history">
            <li v-for="plan in displayedPlans" :key="plan.id">
              <span :class="{ 'home-history__manual-date': plan.isManual }">
                {{ formatPlanDate(plan) }}
                <template v-if="planLocation(plan)"> · {{ planLocation(plan) }}</template>
                <template v-if="planCity(plan)"> · {{ planCity(plan) }}</template>
                <template v-if="plan.appName"> · {{ plan.appName }}</template>
              </span>
              <template v-if="plan.isManual">
                <span>{{ t('home.manualEntry') }}</span>
              </template>
              <template v-else>
                <span>
                  {{ formatPercent(plan.startSocPercent, 0) }} →
                  {{ formatPercent(plan.finalSocPercent, 0) }}
                </span>
                <span>{{
                  plan.chargerType === 'fast' ? t('home.fastCharge') : t('home.slowCharge')
                }}</span>
              </template>
              <span>{{ kilowattHours(plan.energyKwh ?? 0) }}</span>
              <strong>{{ formatMoney(plan.totalCost ?? 0) }}</strong>
            </li>
          </ul>
        </section>
      </section>

      <section v-else-if="activeTab === 'range'" class="home-tab">
        <LiveRangeCard
          v-if="mode === 'driving'"
          :vin="vin"
          :aux-kw="auxKw"
          :calibration-factor="calibration.factor"
          :refresh-key="status?.recordedAt ?? null"
        />
        <section class="card">
          <h2>{{ t('home.rangeTitle') }}</h2>
          <div class="home-grid home-grid--2">
            <div class="home-stat">
              <span>{{ t('home.currentCharge') }}</span>
              <strong>{{ formatPercent(status.evSocPercent, 1) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.usableBattery') }}</span>
              <strong>{{ kilowattHours(RANGE_MODEL.usableBatteryKwh) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.historyConsumption') }}</span>
              <strong>
                {{
                  calibration.averageKwhPer100Km === null
                    ? t('home.noHistory')
                    : consumption(calibration.averageKwhPer100Km)
                }}
              </strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.historyDays') }}</span>
              <strong>{{ calibration.days }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.calibrationFactor') }}</span>
              <strong>{{ formatNumber(calibration.factor, 2) }}</strong>
            </div>
          </div>
          <p class="home-note">
            {{ t('home.modelDescription', { aux: formatNumber(auxKw, 2) }) }}
          </p>
        </section>

        <section class="card home-range-table">
          <div class="home-range-row home-range-row--head">
            <span>{{ t('home.speedColumn') }}</span>
            <span>{{ t('home.consumptionColumn') }}</span>
            <span>{{ t('home.rangeColumn') }}</span>
            <span>{{ t('home.fullRangeColumn') }}</span>
            <span>{{ t('home.costPer100KmColumn') }}</span>
          </div>
          <div v-for="estimate in estimates" :key="estimate.speedKmh" class="home-range-row">
            <strong>{{ measure('speed', estimate.speedKmh) }}</strong>
            <span>{{ consumption(estimate.consumptionKwhPer100Km) }}</span>
            <strong>{{ measure('distance', estimate.rangeKm) }}</strong>
            <strong>{{ measure('distance', estimate.fullRangeKm) }}</strong>
            <span>{{ formatCostPer100Km(estimate.consumptionKwhPer100Km) }}</span>
          </div>
        </section>
        <p v-if="averageCostPerKwh !== null" class="home-note">
          {{ t('home.averageKwhCost', { cost: formatMoney(averageCostPerKwh) }) }}
        </p>
        <p class="home-note">
          {{ t('home.carIndicatedRange', { range: measure('distance', status.electricRangeKm) }) }}
        </p>
      </section>

      <section v-else class="home-tab">
        <section class="card">
          <h2>{{ t('home.quickCheck') }}</h2>
          <div class="home-grid home-grid--2">
            <div class="home-stat">
              <span>{{ t('home.tireFL') }}</span>
              <strong>{{ measure('pressure', status.tyrePressureFrontLeft) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.tireFR') }}</span>
              <strong>{{ measure('pressure', status.tyrePressureFrontRight) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.tireRL') }}</span>
              <strong>{{ measure('pressure', status.tyrePressureRearLeft) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.tireRR') }}</span>
              <strong>{{ measure('pressure', status.tyrePressureRearRight) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.battery12v') }}</span>
              <strong>{{ voltage(status.batteryVoltage) }}</strong>
            </div>
            <div class="home-stat">
              <span>{{ t('home.odometer') }}</span>
              <strong>{{ measure('distance', status.odometerKm) }}</strong>
            </div>
          </div>
        </section>

        <section class="card">
          <h2>{{ t('home.maintenanceTitle') }}</h2>
          <p v-if="maintenance.length === 0" class="home-note">{{ t('home.maintenanceEmpty') }}</p>
          <ul class="home-maintenance">
            <li v-for="item in maintenance" :key="item.id">
              <div class="home-maintenance__head">
                <strong>{{ item.name }}</strong>
                <span class="home-due" :class="`home-due--${item.dueStatus}`">
                  {{ dueLabel(item.dueStatus) }}
                </span>
              </div>
              <p v-if="item.notes" class="home-note">{{ item.notes }}</p>
              <div class="home-maintenance__meta">
                <span v-if="item.kmRemaining !== null">{{
                  measure('distance', item.kmRemaining)
                }}</span>
                <span v-if="item.daysRemaining !== null">
                  {{ t('home.daysRemaining', { days: item.daysRemaining }) }}
                </span>
              </div>
            </li>
          </ul>
        </section>
      </section>

      <nav class="home-tabs" :aria-label="t('home.title')">
        <button
          v-for="tab in tabs"
          :key="tab.id"
          type="button"
          class="home-tab-button"
          :class="{ 'home-tab-button--active': activeTab === tab.id }"
          :aria-pressed="activeTab === tab.id"
          @click="activeTab = tab.id"
        >
          <font-awesome-icon :icon="tab.icon" />
          <span>{{ tab.label }}</span>
        </button>
      </nav>
    </template>

    <ManualChargingModal
      :open="pendingModalPlan !== null"
      :vin="vin ?? ''"
      :plan="pendingModalPlan"
      @close="closePending"
      @saved="onPendingSaved"
    />
  </div>
</template>
