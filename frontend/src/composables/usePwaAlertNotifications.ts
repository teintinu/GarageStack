import { watch } from 'vue'

export interface PwaAlertNotification {
  /** Stable identity for as long as the condition is present, so it notifies once. */
  key: string
  /** A condition with the same tag replaces the previous OS notification of its kind. */
  tag: string
  title: string
  body: string
}

interface NotificationOptionsWithRenotify extends NotificationOptions {
  renotify?: boolean
}

/**
 * Shows the home page's safety alerts and car problems as operating system notifications.
 * Web notifications cannot carry a custom sound; leaving silent false lets the device play its
 * normal notification sound if the user has allowed notifications for the PWA.
 */
export function usePwaAlertNotifications(source: () => PwaAlertNotification[]) {
  const notified = new Set<string>()

  async function show(item: PwaAlertNotification): Promise<void> {
    if (!('Notification' in window) || Notification.permission !== 'granted') return
    const options: NotificationOptionsWithRenotify = {
      body: item.body,
      icon: '/pwa-192x192.png',
      badge: '/badge-96x96.png',
      tag: item.tag,
      renotify: true,
      silent: false,
      data: { url: '/' },
    }
    try {
      const registration =
        'serviceWorker' in navigator ? await navigator.serviceWorker.getRegistration() : undefined
      if (registration) await registration.showNotification(item.title, options)
      else new Notification(item.title, options)
    } catch {
      // Some platforms only allow notifications from a service worker; permission is already
      // granted, so losing one is better than making the alert itself fail.
    }
  }

  watch(
    source,
    (items) => {
      const active = new Set(items.map((item) => item.key))
      for (const key of notified) if (!active.has(key)) notified.delete(key)
      for (const item of items) {
        if (notified.has(item.key)) continue
        notified.add(item.key)
        void show(item)
      }
    },
    { immediate: true, deep: true },
  )
}
