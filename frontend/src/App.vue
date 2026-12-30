<script setup lang="ts">
import '@/assets/notifications.css'
import '@/assets/demo.css'
import { computed, ref, watch, onBeforeUnmount, defineAsyncComponent } from 'vue'
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import { useAuthStore } from '@/stores/auth'
import { useConnection } from '@/composables/useConnection'
import { useVehicleStore } from '@/stores/vehicle'
import AccountModal from '@/components/AccountModal.vue'
import AppMeta from '@/components/AppMeta.vue'
import SettingsButton from '@/components/SettingsButton.vue'
import SidebarStatus from '@/components/SidebarStatus.vue'
import UserAvatar from '@/components/UserAvatar.vue'
import NotificationPanel from '@/components/NotificationPanel.vue'
import CountBadge from '@/components/CountBadge.vue'
import DemoBanner from '@/components/DemoBanner.vue'
import DetailModal from '@/components/DetailModal.vue'
import PwaInstallModal from '@/components/PwaInstallModal.vue'
import VehicleSwitcher from '@/components/VehicleSwitcher.vue'
import RefreshBar from '@/components/RefreshBar.vue'

const DemoControlsModal = defineAsyncComponent(() => import('@/components/DemoControlsModal.vue'))
import { useNotifications, prependNotification } from '@/composables/useNotifications'
import { useBrowserNotifications } from '@/composables/useBrowserNotifications'
import { useSignalR } from '@/composables/useSignalR'
import { useGatewayStatus } from '@/composables/useGatewayStatus'
import { useClimateRunStore } from '@/stores/climateRun'
import { useChargeLimitStore } from '@/stores/chargeLimit'
import { useNow } from '@/composables/useNow'
import { useSettledAvailability } from '@/composables/useSettledAvailability'
import { useFavicon } from '@/composables/useFavicon'
import { usePageTitle } from '@/composables/usePageTitle'
import { useScreenWakeLock } from '@/composables/useScreenWakeLock'
import { usePhoneGpsRecorder } from '@/composables/usePhoneGpsRecorder'
import { useRefresh } from '@/composables/useRefresh'
import { useVehicleCommand } from '@/composables/useVehicleCommand'
import { usePullToRefresh } from '@/composables/usePullToRefresh'
import { useVehicleNotificationTidy } from '@/composables/useVehicleNotificationTidy'
import { useEscapeKey } from '@/composables/useEscapeKey'
import { useAvatarPaint } from '@/composables/useAvatarPaint'
import { autoLockApi } from '@/services/autoLockApi'
import { mayPlugIn } from '@/utils/vehicleType'
import { chargingPowerKw, homeMode } from '@/utils/homeMode'
import { estimateCharging } from '@/utils/chargingCalculator'
import { autoStopSoc } from '@/utils/chargeLimit'
import { formatTime } from '@/utils/format'

const isDemoMode = import.meta.env.VITE_DEMO_MODE === 'true'
const demoControlsOpen = ref(false)
const accountOpen = ref(false)

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
useAvatarPaint(() => auth.username)
// The log viewer reads the server's log files as they are: nothing of it is saved for offline use,
// so its menu entry is not offered without the server.
const connection = useConnection()
const vehicleStore = useVehicleStore()
const { send: sendVehicleCommand } = useVehicleCommand()
const chargeLimit = useChargeLimitStore()
const now = useNow(30_000)
const vehicleStatus = computed(() => vehicleStore.currentStatus)
const {
  canRefresh: canRefreshTopbar,
  refreshing: refreshingTopbar,
  disabled: refreshTopbarDisabled,
  refresh: refreshTopbar,
} = useRefresh()
const activeVehicleMode = computed(() =>
  vehicleStatus.value ? homeMode(vehicleStatus.value) : null,
)
const chargingEndsAt = computed(() => {
  const car = vehicleStatus.value
  if (!car || activeVehicleMode.value !== 'charging' || car.evSocPercent === null) return null
  const power = chargingPowerKw(car)
  if (power === null) return null
  const targetSocPercent = chargeLimit.autoStop
    ? autoStopSoc(chargeLimit.targetSocPercent)
    : chargeLimit.targetSocPercent
  const estimate = estimateCharging(car.evSocPercent, {
    activationFee: 0,
    pricePerKwh: 0,
    idlePricePerMinute: 0,
    graceMinutes: 0,
    targetSocPercent,
    powerKw: power,
  })
  if (!(estimate.timeMinutes > 0)) return null
  return new Date(now.value + estimate.timeMinutes * 60_000)
})
const activeVehicleModeLabel = computed(() => {
  const mode = activeVehicleMode.value
  if (!mode) return ''
  if (mode === 'charging' && chargingEndsAt.value) {
    return t('home.modes.chargingUntil', { time: formatTime(chargingEndsAt.value) })
  }
  return t(`home.modes.${mode}`)
})
// A plain hybrid never charges from a plug, so its menu has no charge history.
const showsChargeHistory = computed(() => mayPlugIn(vehicleStore.effectiveVehicleType))

// A car flips to offline for a minute or so whenever a few polls in a row fail, which while
// driving is any stretch of weak signal: the app only says so once it lasts.
const isAvailable = useSettledAvailability(
  () => vehicleStatus.value?.isAvailable,
  () => vehicleStore.activeVehicle?.id,
)
// A gateway that cannot sign in to MG gets nothing from any car: that, not the car, is the news.
const gateway = useGatewayStatus()
const climateRun = useClimateRunStore()
const gatewaySignedOut = computed(() => gateway.signedIn.value === false)
const climateActive = computed(
  () => vehicleStatus.value?.climateOn === true || climateRun.active != null,
)
// The server accepts the maximum refresh when the car is not being driven: parked or charging.
const climateCanActivate = computed(
  () => vehicleStatus.value?.engineRunning !== true && (vehicleStatus.value?.speed ?? 0) < 1,
)
const climateLabel = computed(() =>
  climateActive.value ? t('home.maxClimateStop') : t('home.maxClimateStart'),
)
const climateBusy = ref(false)
const climateStopConfirmOpen = ref(false)

async function toggleClimate() {
  const vin = vehicleStore.activeVin
  if (!vin || climateBusy.value) return
  if (climateActive.value) {
    climateStopConfirmOpen.value = true
    return
  }
  climateBusy.value = true
  try {
    await climateRun.startMax(vin)
  } finally {
    climateBusy.value = false
  }
}

async function confirmStopClimate() {
  climateStopConfirmOpen.value = false
  const vin = vehicleStore.activeVin
  if (!vin || climateBusy.value) return
  climateBusy.value = true
  try {
    await sendVehicleCommand(vin, 'climate', 'off')
    await climateRun.fetchRun(vin)
  } finally {
    climateBusy.value = false
  }
}

const lockAttempting = ref(false)
let lockPoll: ReturnType<typeof setInterval> | null = null
let lockPollVin: string | null = null
let lockPollInFlight = false

async function refreshLockAttempt() {
  const vin = vehicleStore.activeVin
  if (!vin || lockPollInFlight) return
  lockPollInFlight = true
  try {
    const rule = await autoLockApi.get(vin)
    if (vehicleStore.activeVin !== vin) return
    lockAttempting.value = rule.lockAttempting
  } catch {
    // Keep the last known indication; telemetry still says whether the car is locked.
  } finally {
    lockPollInFlight = false
  }
}

function stopLockPolling() {
  if (lockPoll) clearInterval(lockPoll)
  lockPoll = null
  lockPollVin = null
}

function syncLockPolling() {
  const vin = vehicleStore.activeVin
  const shouldPoll = Boolean(vin) && auth.isAuthenticated && vehicleStatus.value?.isLocked !== true
  if (!shouldPoll) {
    stopLockPolling()
    lockAttempting.value = false
    return
  }
  if (lockPoll && lockPollVin === vin) return
  stopLockPolling()
  lockPollVin = vin
  void refreshLockAttempt()
  lockPoll = setInterval(() => {
    if (document.visibilityState === 'hidden') return
    void refreshLockAttempt()
  }, 5000)
}

const lockState = computed(() => {
  if (!vehicleStore.activeVin) return null
  const locked = vehicleStatus.value?.isLocked
  if (locked === true) {
    return { icon: 'lock', label: t('topbar.locked'), trying: false, unlocked: false }
  }
  if (locked === false) {
    return lockAttempting.value
      ? { icon: 'lock', label: t('topbar.locking'), trying: true, unlocked: true }
      : { icon: 'lock-open', label: t('topbar.unlocked'), trying: false, unlocked: true }
  }
  return lockAttempting.value
    ? { icon: 'lock', label: t('topbar.locking'), trying: true, unlocked: false }
    : { icon: 'lock', label: t('topbar.lockUnknown'), trying: false, unlocked: false }
})

const lockBusy = ref(false)
const unlockConfirmOpen = ref(false)
const lockActionLabel = computed(() =>
  vehicleStatus.value?.isLocked === true ? t('control.unlock') : t('control.lock'),
)

async function sendLock(value: 'True' | 'False') {
  const vin = vehicleStore.activeVin
  if (!vin || lockBusy.value) return
  lockBusy.value = true
  try {
    const sent = await sendVehicleCommand(vin, 'lock', value)
    if (sent) lockAttempting.value = value === 'True'
  } finally {
    lockBusy.value = false
  }
}

function handleLockClick() {
  if (!vehicleStore.activeVin || lockBusy.value) return
  if (vehicleStatus.value?.isLocked === true) {
    unlockConfirmOpen.value = true
    return
  }
  void sendLock('True')
}

async function confirmUnlock() {
  unlockConfirmOpen.value = false
  await sendLock('False')
}

watch(
  [() => vehicleStore.activeVin, () => auth.isAuthenticated, () => vehicleStatus.value?.isLocked],
  syncLockPolling,
  { immediate: true },
)

const {
  notifications,
  unreadCount,
  panelOpen,
  loading,
  fetchError: notificationFetchError,
  actionError: notificationActionError,
  fetchNotifications,
  togglePanel,
  closePanel,
  archiveNotification,
  archiveAllNotifications,
  deleteNotification,
  deleteAllNotifications,
} = useNotifications()

// The unread badge is visible text inside both notification buttons, so their names carry the
// count as well: a screen reader announces it (the badge itself is hidden from them, or it would
// be read twice), and someone using voice control can say what they see.
const notificationsLabel = computed(() =>
  unreadCount.value > 0
    ? t('notifications.titleUnread', { count: unreadCount.value })
    : t('notifications.title'),
)

const vehicleId = computed(() => vehicleStore.activeVehicle?.id ?? null)

const availabilityToast = ref<'online' | 'offline' | null>(null)
let toastTimer: ReturnType<typeof setTimeout> | null = null

watch(isAvailable, (now, prev) => {
  if (prev === null || now === null) return
  if (now === prev) return
  if (toastTimer) clearTimeout(toastTimer)
  availabilityToast.value = now ? 'online' : 'offline'
  toastTimer = setTimeout(() => {
    availabilityToast.value = null
  }, 5000)
})

onBeforeUnmount(() => {
  if (toastTimer) clearTimeout(toastTimer)
  stopLockPolling()
})

useFavicon()
usePageTitle()
useScreenWakeLock()
usePhoneGpsRecorder()
// Per-car notification types follow the cars on the account.
useVehicleNotificationTidy()
const browserNotifications = useBrowserNotifications()

const {
  connected: signalRConnected,
  start: startSignalR,
  stop: stopSignalR,
} = useSignalR({
  onTelemetryUpdated: (snapshot) => vehicleStore.applyLiveStatus(snapshot),
  onNotificationReceived: (notification) => {
    prependNotification(notification)
    void browserNotifications.show(notification)
  },
  onTripCompleted: () => vehicleStore.notifyTripCompleted(),
  onCommandResult: (result) => vehicleStore.applyCommandResult(result),
  onGatewayStatus: (status) => gateway.apply(status),
  onClimateRunChanged: (id) => climateRun.onChanged(id),
  // Telemetry that arrived while the connection was down never reached this page.
  onReconnected: () => {
    if (vehicleStore.activeVin) {
      void vehicleStore.fetchStatus(vehicleStore.activeVin)
      void chargeLimit.fetchLimit(vehicleStore.activeVin)
    }
    if (vehicleStore.activeVehicle) climateRun.onChanged(vehicleStore.activeVehicle.id)
    void gateway.refresh()
  },
})

// Only show "paused" once we've actually attempted a connection, not during the
// brief window before startSignalR() is first called.
const signalRAttempted = ref(false)

// The connection follows both the vehicle and the session: the vehicle store keeps its data
// across a logout, so watching the vehicle id alone would never restart live updates after
// signing back in within the same tab. start() closes any existing connection first.
// Immediate: a page that opens on the car this browser saved has the vehicle and the session from
// the start, and the vehicle list then names the same car again, so neither would ever change.
watch(
  [vehicleId, () => auth.isAuthenticated],
  ([id, authenticated]) => {
    if (id && authenticated) {
      signalRAttempted.value = true
      startSignalR(id)
      void gateway.refresh()
      if (vehicleStore.activeVin) {
        void climateRun.fetchRun(vehicleStore.activeVin)
        void chargeLimit.fetchLimit(vehicleStore.activeVin)
      }
    } else if (!authenticated) {
      signalRAttempted.value = false
      stopSignalR()
    }
  },
  { immediate: true },
)

const isInitialLoading = computed(() => vehicleStore.loading && !vehicleStore.currentStatus)

const menuOpen = ref(false)
const isLoginRoute = computed(() => route.name === 'login')
const mainContent = ref<HTMLElement | null>(null)

usePullToRefresh(mainContent, {
  onRefresh: () => refreshTopbar(),
  canRefresh: () => canRefreshTopbar.value && !refreshTopbarDisabled.value,
})

function toggleMenu() {
  menuOpen.value = !menuOpen.value
}

function closeMenu() {
  menuOpen.value = false
}

// The route watcher below closes the menu after a navigation, but a link to the page already open
// navigates nowhere: tapping the brand on the dashboard, or the current page's entry, left the
// drawer open. Any link in it closes it now.
function closeMenuOnLink(event: MouseEvent) {
  if (event.target instanceof Element && event.target.closest('a')) closeMenu()
}

// Escape closes the mobile menu and puts focus back on the button that opened it.
const hamburger = ref<HTMLButtonElement | null>(null)
useEscapeKey(
  () => menuOpen.value,
  () => {
    closeMenu()
    hamburger.value?.focus()
  },
)

async function logout() {
  accountOpen.value = false
  await stopSignalR()
  await auth.logout()
  // loggedOut tells the login page this was deliberate, so OIDC auto-login does not
  // immediately sign the user back in through the provider's still-valid session.
  await router.replace({ name: 'login', query: { loggedOut: '1' } })
}

watch(
  () => route.path,
  () => {
    menuOpen.value = false
    mainContent.value?.scrollTo({ top: 0 })
  },
)
</script>

<template>
  <RouterView v-if="isLoginRoute" />

  <div v-else class="app-layout" :class="{ 'has-demo-banner': isDemoMode }">
    <DemoBanner v-if="isDemoMode" />

    <!-- Mobile topbar -->
    <header class="mobile-topbar">
      <button
        ref="hamburger"
        class="hamburger"
        aria-controls="app-sidebar"
        :aria-expanded="menuOpen"
        :aria-label="t('nav.menuLabel')"
        @click="toggleMenu"
      >
        <font-awesome-icon :icon="menuOpen ? 'xmark' : 'bars'" />
      </button>
      <div v-if="route.name === 'home' && vehicleStore.activeVin" class="mobile-topbar__vehicle">
        <span class="mobile-topbar__vehicle-name">Fumaresia</span>
        <span
          v-if="activeVehicleModeLabel"
          class="mobile-topbar__vehicle-status"
          :class="{ 'mobile-topbar__vehicle-status--charging': activeVehicleMode === 'charging' }"
        >
          {{ activeVehicleModeLabel }}
        </span>
      </div>
      <!-- The page's heading, info button and caption, which ViewHeader moves here on a phone. -->
      <div id="mobile-topbar-title" class="mobile-topbar__title" />
      <div class="mobile-topbar__actions">
        <!-- The page's own buttons, which ViewHeader moves here on a phone. -->
        <div id="mobile-topbar-page-actions" class="mobile-topbar__slot" />
        <span class="mobile-topbar__indicators">
          <button
            v-if="vehicleStore.activeVin"
            type="button"
            class="topbar-status topbar-status--button topbar-status--climate"
            :class="{ 'topbar-status--active': climateActive }"
            :disabled="climateBusy || (!climateActive && !climateCanActivate)"
            :aria-pressed="climateActive"
            :aria-label="climateLabel"
            :title="climateLabel"
            @click="toggleClimate"
          >
            <font-awesome-icon icon="snowflake" :spin="climateActive" />
          </button>
          <button
            v-if="lockState"
            type="button"
            class="topbar-status topbar-status--button topbar-status--lock"
            :class="{
              'topbar-status--unlocked': lockState.unlocked,
              'topbar-status--locked': vehicleStatus?.isLocked === true,
            }"
            :disabled="lockBusy"
            :aria-label="lockActionLabel"
            :title="lockActionLabel"
            @click="handleLockClick"
          >
            <font-awesome-icon :icon="lockState.icon" :shake="lockState.trying" />
          </button>
        </span>
      </div>
      <!-- The car's data being fetched; the open menu shows it on its Refresh button instead. -->
      <RefreshBar v-if="!menuOpen" :active="vehicleStore.loading || refreshingTopbar" />
    </header>

    <!-- Backdrop (mobile only) -->
    <div v-if="menuOpen" class="sidebar-backdrop" @click="closeMenu" />

    <!-- Sidebar + main body (fills the space below the topbar) -->
    <div class="app-body">
      <!-- Sidebar / drawer -->
      <nav
        id="app-sidebar"
        class="sidebar"
        :class="{ 'sidebar--open': menuOpen }"
        @click="closeMenuOnLink"
      >
        <RouterLink to="/" class="sidebar-brand">
          <font-awesome-icon icon="car" />
          <span>GarageStack</span>
        </RouterLink>
        <ul class="sidebar-nav">
          <li>
            <RouterLink to="/" exact-active-class="active">
              <font-awesome-icon icon="house" />
              <span>{{ t('nav.home') }}</span>
            </RouterLink>
          </li>
          <li>
            <RouterLink to="/dashboard" active-class="active">
              <font-awesome-icon icon="gauge-high" />
              <span>{{ t('nav.dashboard') }}</span>
            </RouterLink>
          </li>
          <li>
            <RouterLink to="/statistics" active-class="active">
              <font-awesome-icon icon="chart-line" />
              <span>{{ t('nav.statistics') }}</span>
            </RouterLink>
          </li>
          <li>
            <RouterLink to="/map" active-class="active">
              <font-awesome-icon icon="map" />
              <span>{{ t('nav.map') }}</span>
            </RouterLink>
          </li>
          <li>
            <RouterLink to="/trip-log" active-class="active">
              <font-awesome-icon icon="book" />
              <span>{{ t('nav.tripLog') }}</span>
            </RouterLink>
          </li>
          <li v-if="showsChargeHistory">
            <RouterLink to="/charge-history" active-class="active">
              <font-awesome-icon icon="plug-circle-bolt" />
              <span>{{ t('nav.chargeHistory') }}</span>
            </RouterLink>
          </li>
          <li>
            <RouterLink to="/planner" active-class="active">
              <font-awesome-icon icon="calendar-check" />
              <span>{{ t('nav.planner') }}</span>
            </RouterLink>
          </li>
          <li v-if="connection.reachable">
            <RouterLink to="/logs" active-class="active">
              <font-awesome-icon icon="file-lines" />
              <span>{{ t('nav.logs') }}</span>
            </RouterLink>
          </li>
        </ul>

        <div class="sidebar-footer">
          <VehicleSwitcher />
          <div
            v-if="signalRAttempted && !signalRConnected"
            class="sidebar-online-status sidebar-online-status--offline"
          >
            <font-awesome-icon icon="triangle-exclamation" aria-hidden="true" />
            <span class="sidebar-footer__text">{{ t('common.liveUpdatesPaused') }}</span>
          </div>
          <div v-if="isInitialLoading" class="sidebar-timestamp">
            <span class="skeleton skeleton--icon" />
            <span class="skeleton skeleton--text skeleton--text-md" />
          </div>
          <!-- The car's connection, Refresh and the data's age, each opening its details. -->
          <SidebarStatus
            v-else
            :available="isAvailable"
            :gateway-signed-out="gatewaySignedOut"
            :live-updates="signalRAttempted ? signalRConnected : null"
          />
          <button
            v-if="isDemoMode"
            class="sidebar-action sidebar-demo-btn"
            :class="{ 'is-active': demoControlsOpen }"
            @click="demoControlsOpen = !demoControlsOpen"
          >
            <font-awesome-icon :icon="['fas', 'flask']" />
            <span>{{ t('demo.controlPanel') }}</span>
          </button>
          <button
            class="sidebar-action sidebar-notif-btn"
            :aria-label="notificationsLabel"
            @click="togglePanel"
          >
            <font-awesome-icon icon="bell" />
            <span>{{ t('notifications.title') }}</span>
            <CountBadge :count="unreadCount" alert />
          </button>

          <SettingsButton />
          <!-- Who is signed in; opens the account, where Log out is. -->
          <button
            type="button"
            class="sidebar-action sidebar-account-btn"
            :title="auth.username"
            :aria-label="t('account.open', { name: auth.username })"
            @click="accountOpen = true"
          >
            <UserAvatar :name="auth.username" />
            <span class="sidebar-account-btn__name">{{ auth.username }}</span>
          </button>
          <AppMeta />
        </div>
      </nav>

      <main ref="mainContent" class="main-content">
        <!-- Keyed on the user's switches of car, so the page mounts afresh and loads the new car.
             Not on the VIN itself: that arrives after a sign-in and would mount every page twice. -->
        <RouterView v-slot="{ Component }">
          <component :is="Component" :key="vehicleStore.switchCount" />
        </RouterView>
      </main>
    </div>

    <!-- Always there, so a screen reader announces the toast when it appears inside. -->
    <div role="status" aria-live="polite">
      <Transition name="availability-toast">
        <div
          v-if="availabilityToast"
          class="availability-toast"
          :class="`availability-toast--${availabilityToast}`"
        >
          <font-awesome-icon
            :icon="availabilityToast === 'online' ? 'wifi' : 'triangle-exclamation'"
          />
          {{ availabilityToast === 'online' ? t('vehicle.wentOnline') : t('vehicle.wentOffline') }}
        </div>
      </Transition>
    </div>

    <NotificationPanel
      :open="panelOpen"
      :notifications="notifications"
      :loading="loading"
      :fetch-error="notificationFetchError"
      :action-error="notificationActionError"
      @retry="fetchNotifications"
      @close="closePanel"
      @archive="archiveNotification"
      @archive-all="archiveAllNotifications"
      @delete="deleteNotification"
      @delete-all="deleteAllNotifications"
    />

    <DemoControlsModal
      v-if="isDemoMode"
      :open="demoControlsOpen"
      @close="demoControlsOpen = false"
    />
    <AccountModal :open="accountOpen" @close="accountOpen = false" @logout="logout" />
    <DetailModal
      :open="unlockConfirmOpen"
      :title="t('control.confirmUnlock')"
      @close="unlockConfirmOpen = false"
    >
      <p class="text-muted">{{ t('control.unlockBody') }}</p>
      <template #footer>
        <button type="button" class="btn btn-outline-secondary" @click="unlockConfirmOpen = false">
          {{ t('common.cancel') }}
        </button>
        <button
          type="button"
          class="btn btn-primary"
          data-test="unlock-confirm"
          :disabled="lockBusy"
          @click="confirmUnlock"
        >
          <font-awesome-icon icon="lock-open" />
          {{ t('control.unlock') }}
        </button>
      </template>
    </DetailModal>
    <DetailModal
      :open="climateStopConfirmOpen"
      :title="t('control.confirmClimateOff')"
      @close="climateStopConfirmOpen = false"
    >
      <p class="text-muted">{{ t('control.climateOffBody') }}</p>
      <template #footer>
        <button
          type="button"
          class="btn btn-outline-secondary"
          @click="climateStopConfirmOpen = false"
        >
          {{ t('common.cancel') }}
        </button>
        <button
          type="button"
          class="btn btn-primary"
          data-test="climate-stop-confirm"
          :disabled="climateBusy"
          @click="confirmStopClimate"
        >
          <font-awesome-icon icon="snowflake" />
          {{ t('home.maxClimateStop') }}
        </button>
      </template>
    </DetailModal>
    <PwaInstallModal />
  </div>
</template>
