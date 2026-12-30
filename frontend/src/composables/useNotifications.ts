import { ref, computed, watch, onMounted, onUnmounted, getCurrentInstance } from 'vue'
import { notificationsApi, type AppNotification } from '@/services/notificationsApi'
import { useAuthStore } from '@/stores/auth'
import { useUiSettingsStore } from '@/stores/settingsUi'
import {
  isCategoryShown,
  notificationCategoryId,
  shownForCar,
  vehicleExclusionsOf,
} from '@/utils/notificationCategories'
import { asError } from '@/utils/errors'

const notifications = ref<AppNotification[]>([])

type BadgingNavigator = Navigator & {
  setAppBadge?: (count?: number) => Promise<void>
  clearAppBadge?: () => Promise<void>
}

function syncBadge(count: number) {
  if (typeof navigator === 'undefined') return
  const nav = navigator as BadgingNavigator
  if (count > 0) {
    nav.setAppBadge?.(count)
  } else {
    nav.clearAppBadge?.()
  }
}

export function prependNotification(notification: AppNotification) {
  // A live notification is new, so it is never archived. Defaulting the flag keeps a payload
  // from an older API version out of the panel's "neither tab" gap, where a missing value
  // matches neither the active nor the archived filter.
  notifications.value = [
    {
      ...notification,
      isArchived: notification.isArchived ?? false,
      isRead: notification.isRead ?? false,
    },
    ...notifications.value,
  ]
}
const panelOpen = ref(false)
const loading = ref(false)
// Kept as the failures themselves; the panel translates them (useErrorMessage).
const fetchError = ref<Error | null>(null)
const actionError = ref<Error | null>(null)

/**
 * Owns the in-app notification list: fetching, the user's per-category exclusion filter,
 * unread badge sync (both the PWA app badge and the bell icon), service-worker push wiring,
 * and the archive/delete actions. The underlying state (`notifications`, `panelOpen`, etc.) is
 * module-level, not per-call - every component calling this composable shares one list, so
 * e.g. archiving a notification in one place updates it everywhere. Fetches automatically
 * whenever auth state changes (via a watcher, not onMounted, since App.vue stays mounted
 * across login rather than remounting).
 */
export function useNotifications() {
  const auth = useAuthStore()
  const uiSettings = useUiSettingsStore()

  // Empty exclusion list means "no filter" (show every type). A notification is hidden only
  // when its category resolves to a known id AND that id is excluded - a null/unrecognized
  // category (never selectable in the checklist) is always shown, even while a filter is active.
  const visibleNotifications = computed(() => {
    const excluded = uiSettings.notificationTypeExclusions
    const included = uiSettings.notificationTypeInclusions
    const byVehicle = uiSettings.notificationTypeExclusionsByVehicle
    return notifications.value.filter((n) =>
      isCategoryShown(
        notificationCategoryId(n.category),
        excluded,
        included,
        vehicleExclusionsOf(byVehicle, n.vehicleId),
      ),
    )
  })

  const unreadCount = computed(
    () => visibleNotifications.value.filter((n) => !n.isArchived && !n.isRead).length,
  )

  // One place updates the icon: every fetch, live push, archive and delete changes this count.
  watch(unreadCount, (count) => syncBadge(count), { immediate: true })

  async function fetchNotifications() {
    loading.value = true
    fetchError.value = null
    try {
      notifications.value = await notificationsApi.list()
    } catch (err) {
      fetchError.value = asError(err)
    } finally {
      loading.value = false
    }
  }

  function onSwMessage(event: MessageEvent) {
    if (event.data?.type === 'NOTIFICATION_RECEIVED') {
      fetchNotifications()
    }
  }

  /** Tells the server the user has seen what arrived; the badge and the bell clear at once. */
  async function markAllRead() {
    if (!auth.isAuthenticated) return
    try {
      await notificationsApi.markAllRead()
      notifications.value.forEach((n) => {
        n.isRead = true
      })
    } catch (err) {
      console.error('Failed to mark notifications read', err)
    }
  }

  async function markAllReadAndFetch() {
    await markAllRead()
    await fetchNotifications()
  }

  function onVisibilityChange() {
    if (document.hidden || !auth.isAuthenticated) return
    void markAllReadAndFetch()
  }

  // Use a watch instead of onMounted so initialization also fires when the user
  // logs in from the login page (App.vue stays mounted throughout; onMounted would
  // only run once, before auth is established on a cold start on /login).
  watch(
    () => auth.isAuthenticated,
    (authenticated) => {
      if (authenticated) {
        if (document.hidden) void fetchNotifications()
        else void markAllReadAndFetch()
        navigator.serviceWorker?.addEventListener('message', onSwMessage)
      } else {
        navigator.serviceWorker?.removeEventListener('message', onSwMessage)
        notifications.value = []
      }
    },
    { immediate: true },
  )

  if (getCurrentInstance()) {
    onMounted(() => {
      document.addEventListener('visibilitychange', onVisibilityChange)
    })
    onUnmounted(() => {
      navigator.serviceWorker?.removeEventListener('message', onSwMessage)
      document.removeEventListener('visibilitychange', onVisibilityChange)
    })
  }

  // Every panel action reports its failure the same way: logged, and shown above the list.
  async function act(what: string, action: () => Promise<void>) {
    actionError.value = null
    try {
      await action()
    } catch (err) {
      console.error(`Failed to ${what}`, err)
      actionError.value = asError(err)
    }
  }

  const archiveNotification = (id: number) =>
    act('archive notification', async () => {
      await notificationsApi.archive(id)
      const n = notifications.value.find((n) => n.id === id)
      if (n) {
        n.isArchived = true
        n.isRead = true
      }
    })

  // Null for every car; a car's id for what the bell shows filtered to it.
  const archiveAllNotifications = (vehicleId: number | null = null) =>
    act('archive all notifications', async () => {
      await notificationsApi.archiveAll(vehicleId ?? undefined)
      notifications.value.forEach((n) => {
        if (shownForCar(n, vehicleId)) {
          n.isArchived = true
          n.isRead = true
        }
      })
    })

  const deleteNotification = (id: number) =>
    act('delete notification', async () => {
      await notificationsApi.delete(id)
      notifications.value = notifications.value.filter((n) => n.id !== id)
    })

  const deleteAllNotifications = (vehicleId: number | null = null) =>
    act('delete all notifications', async () => {
      await notificationsApi.deleteAll(vehicleId ?? undefined)
      notifications.value = notifications.value.filter((n) => !shownForCar(n, vehicleId))
    })

  function togglePanel() {
    panelOpen.value = !panelOpen.value
    if (panelOpen.value) void markAllReadAndFetch()
  }

  function closePanel() {
    panelOpen.value = false
  }

  return {
    notifications: visibleNotifications,
    unreadCount,
    panelOpen,
    loading,
    fetchError,
    actionError,
    fetchNotifications,
    markAllRead,
    archiveNotification,
    archiveAllNotifications,
    deleteNotification,
    deleteAllNotifications,
    togglePanel,
    closePanel,
  }
}
