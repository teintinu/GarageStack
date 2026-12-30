import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest'
import { defineComponent, ref } from 'vue'
import { flushPromises, mount } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import { createMemoryHistory, createRouter } from 'vue-router'
import App from '../App.vue'
import { resetConnection } from '@/composables/useConnection'
import { setBrowserOnline } from '@/composables/__tests__/connectionStub'
import type { SignalRCallbacks } from '@/composables/useSignalR'

const session = vi.hoisted(() => ({ authenticated: false }))

vi.mock('@/stores/auth', () => ({
  useAuthStore: () => ({
    isAuthenticated: session.authenticated,
    username: 'demo',
    logout: vi.fn<() => void>(),
  }),
}))

const vehicle = vi.hoisted(() => ({
  type: 'bev',
  active: null as { id: number } | null,
  status: null as {
    isAvailable: boolean | null
    isCharging?: boolean | null
    evSocPercent?: number | null
    hvPower?: number | null
    chargerConnected?: boolean | null
    climateOn?: boolean | null
    isLocked?: boolean | null
  } | null,
}))
// What the routed page is keyed on, reactive so a test can play the list arriving or a switch.
const live = vi.hoisted(() => ({
  state: null as { activeVin: string | null; switchCount: number } | null,
}))

vi.mock('@/stores/vehicle', async () => {
  const { reactive } = await import('vue')
  live.state = reactive({ activeVin: null, switchCount: 0 })
  const state = live.state
  return {
    useVehicleStore: () => ({
      currentStatus: vehicle.status,
      activeVehicle: vehicle.active,
      get activeVin() {
        return state.activeVin
      },
      get switchCount() {
        return state.switchCount
      },
      vehicles: [],
      hasMultipleVehicles: false,
      effectiveVehicleType: vehicle.type,
      loading: false,
    }),
  }
})

vi.mock('@/composables/useNotifications', () => ({
  prependNotification: vi.fn<() => void>(),
  useNotifications: () => ({
    notifications: ref([]),
    unreadCount: ref(0),
    panelOpen: ref(false),
    loading: ref(false),
    fetchError: ref(null),
    actionError: ref(null),
    fetchNotifications: vi.fn<() => void>(),
    togglePanel: vi.fn<() => void>(),
    closePanel: vi.fn<() => void>(),
    archiveNotification: vi.fn<() => void>(),
    archiveAllNotifications: vi.fn<() => void>(),
    deleteNotification: vi.fn<() => void>(),
    deleteAllNotifications: vi.fn<() => void>(),
  }),
}))

const signalR = vi.hoisted(() => ({
  start: vi.fn<(vehicleId: number) => void>(),
  callbacks: null as SignalRCallbacks | null,
}))

vi.mock('@/composables/useSignalR', () => ({
  useSignalR: (callbacks: SignalRCallbacks) => {
    signalR.callbacks = callbacks
    return {
      connected: ref(false),
      start: signalR.start,
      stop: vi.fn<() => void>(),
    }
  },
}))

const climateRun = vi.hoisted(() => ({
  onChanged: vi.fn<(vehicleId: number) => void>(),
  fetchRun: vi.fn<(vin: string) => Promise<void>>(),
  startMax: vi.fn<(vin: string) => Promise<boolean>>(),
  active: null as { until: string } | null,
}))

vi.mock('@/stores/climateRun', () => ({ useClimateRunStore: () => climateRun }))

const chargeLimit = vi.hoisted(() => ({
  targetSocPercent: 80 as 80 | 100,
  autoStop: true,
  error: false,
  fetchLimit: vi.fn<(vin: string) => Promise<void>>(),
  saveLimit: vi.fn<(vin: string, target: 80 | 100, stop: boolean) => Promise<void>>(),
}))

vi.mock('@/stores/chargeLimit', () => ({ useChargeLimitStore: () => chargeLimit }))

const autoLock = vi.hoisted(() => ({
  get: vi.fn<() => Promise<{ lockAttempting: boolean }>>(),
}))

vi.mock('@/services/autoLockApi', () => ({
  autoLockApi: { get: autoLock.get, save: vi.fn<() => Promise<never>>() },
}))

const vehicleCommand = vi.hoisted(() => ({
  send: vi.fn<(vin: string, command: string, value: string) => Promise<boolean>>(),
}))

vi.mock('@/composables/useVehicleCommand', () => ({
  useVehicleCommand: () => ({ send: vehicleCommand.send, sending: ref<string | null>(null) }),
}))

const gateway = vi.hoisted(() => ({ signedIn: null as boolean | null }))

vi.mock('@/services/gatewayApi', () => ({
  gatewayApi: { get: () => Promise.resolve({ signedIn: gateway.signedIn }) },
}))

vi.mock('@/composables/useBrowserNotifications', () => ({
  useBrowserNotifications: () => ({ show: vi.fn<() => void>() }),
}))

vi.mock('@/composables/useFavicon', () => ({ useFavicon: vi.fn<() => void>() }))
vi.mock('@/composables/useAvatarPaint', () => ({ useAvatarPaint: vi.fn<() => void>() }))
vi.mock('@/composables/useScreenWakeLock', () => ({ useScreenWakeLock: vi.fn<() => void>() }))
vi.mock('@/composables/usePhoneGpsRecorder', () => ({ usePhoneGpsRecorder: vi.fn<() => void>() }))
vi.mock('@/composables/useVehicleNotificationTidy', () => ({
  useVehicleNotificationTidy: vi.fn<() => void>(),
}))

// Its template imports the app icon from public/, which only Vite resolves.
vi.mock('@/components/PwaInstallModal.vue', () => ({ default: { render: () => null } }))

const i18n = createI18n({
  legacy: false,
  locale: 'en',
  missingWarn: false,
  fallbackWarn: false,
  messages: {
    en: {
      home: {
        modes: {
          parked: 'Parked',
          plugged: 'Plugged in',
          driving: 'Driving',
          charging: 'Charging',
          chargingUntil: 'Charging until {time}',
        },
      },
    },
  },
})
const Page = defineComponent({ render: () => null })
const DetailModalStub = defineComponent({
  props: { open: Boolean, title: String },
  emits: ['close'],
  template:
    '<div v-if="open" class="detail-modal-stub"><h3>{{ title }}</h3><slot /><slot name="footer" /></div>',
})

beforeEach(() => {
  autoLock.get.mockReset()
  autoLock.get.mockResolvedValue({ lockAttempting: false })
  climateRun.fetchRun.mockReset()
  climateRun.fetchRun.mockResolvedValue(undefined)
  climateRun.startMax.mockReset()
  climateRun.startMax.mockResolvedValue(true)
  vehicleCommand.send.mockReset()
  vehicleCommand.send.mockResolvedValue(true)
  chargeLimit.targetSocPercent = 80
  chargeLimit.autoStop = true
  chargeLimit.error = false
  chargeLimit.fetchLimit.mockReset()
  chargeLimit.fetchLimit.mockResolvedValue(undefined)
  chargeLimit.saveLimit.mockReset()
  chargeLimit.saveLimit.mockResolvedValue(undefined)
  climateRun.active = null
})

async function mountAt(path: string) {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: Page },
      { path: '/map', component: Page },
      { path: '/login', name: 'login', component: Page },
    ],
  })
  await router.push(path)
  const wrapper = mount(App, {
    global: {
      plugins: [i18n, router],
      stubs: {
        FontAwesomeIcon: true,
        AppMeta: true,
        SettingsButton: true,
        AccountModal: true,
        UserAvatar: true,
        SidebarStatus: true,
        NotificationPanel: true,
        DemoBanner: true,
        DetailModal: DetailModalStub,
        PwaInstallModal: true,
      },
    },
  })
  await wrapper.find('.hamburger').trigger('click')
  expect(wrapper.find('.sidebar--open').exists()).toBe(true)
  return wrapper
}

describe('App mobile menu', () => {
  it('closes when the brand is tapped on the dashboard it links to', async () => {
    const wrapper = await mountAt('/')

    await wrapper.find('.sidebar-brand').trigger('click')
    await flushPromises()

    expect(wrapper.find('.sidebar--open').exists()).toBe(false)
    expect(wrapper.find('.hamburger').attributes('aria-expanded')).toBe('false')
  })

  it("closes when the current page's own entry is tapped", async () => {
    const wrapper = await mountAt('/map')

    await wrapper.find('.sidebar-nav a[href="/map"]').trigger('click')
    await flushPromises()

    expect(wrapper.find('.sidebar--open').exists()).toBe(false)
  })

  it('stays open for a button in the drawer', async () => {
    const wrapper = await mountAt('/')

    await wrapper.find('.sidebar-notif-btn').trigger('click')
    await flushPromises()

    expect(wrapper.find('.sidebar--open').exists()).toBe(true)
  })
})

describe('App top bar', () => {
  afterEach(() => {
    session.authenticated = false
    vehicle.active = null
    vehicle.status = null
    live.state!.activeVin = null
  })

  // On a phone the page's own buttons land in the slot; with the status indicators they form one
  // evenly spaced group, the slot coming first so the indicators stay at the far end.
  it('keeps the status indicators in one group with the teleported buttons, after them', async () => {
    const wrapper = await mountAt('/')

    const group = wrapper.find('.mobile-topbar__actions')
    const children = group.element.children
    const slot = [...children].find((child) => child.id === 'mobile-topbar-page-actions')
    expect(slot).toBeTruthy()
    expect(children[children.length - 1]?.classList.contains('mobile-topbar__indicators')).toBe(
      true,
    )
  })

  it('names the car Fumaresia beside the menu button', async () => {
    vehicle.active = { id: 7 }
    live.state!.activeVin = 'FAKEVN00000000001'
    const wrapper = await mountAt('/')

    expect(wrapper.find('.mobile-topbar__vehicle-name').text()).toBe('Fumaresia')
    expect(wrapper.find('.mobile-topbar__version').exists()).toBe(false)
  })

  it('animates the charging word in the topbar', async () => {
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, isCharging: true, isLocked: true }
    const wrapper = await mountAt('/')

    expect(wrapper.find('.mobile-topbar__vehicle-status--charging').exists()).toBe(true)
  })

  it('predicts the charging end using the selected target, even without stopping there', async () => {
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = {
      isAvailable: true,
      isCharging: true,
      isLocked: true,
      evSocPercent: 50,
      hvPower: -10,
    }
    chargeLimit.targetSocPercent = 80
    chargeLimit.autoStop = false
    const at80 = await mountAt('/')
    const text80 = at80.find('.mobile-topbar__vehicle-status').text()
    expect(text80).toMatch(/^Charging until /)

    chargeLimit.targetSocPercent = 100
    const at100 = await mountAt('/')
    const text100 = at100.find('.mobile-topbar__vehicle-status').text()
    expect(text100).toMatch(/^Charging until /)
    expect(text100).not.toBe(text80)
  })

  it('spins the climate icon when the car is being climatised', async () => {
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, climateOn: true, isLocked: true }
    const wrapper = await mountAt('/')

    const icon = wrapper.find('.topbar-status--active font-awesome-icon-stub')
    expect(icon.attributes('icon')).toBe('snowflake')
    expect(icon.attributes('spin')).toBe('true')
  })

  it('animates the lock while the backend is still trying to lock it', async () => {
    session.authenticated = true
    vehicle.active = { id: 7 }
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, climateOn: false, isLocked: false }
    autoLock.get.mockResolvedValue({ lockAttempting: true })
    const wrapper = await mountAt('/')
    await flushPromises()

    const icon = wrapper.find('.topbar-status--lock font-awesome-icon-stub')
    expect(icon.attributes('icon')).toBe('lock')
    expect(icon.attributes('shake')).toBe('true')
    expect(wrapper.find('.topbar-status--unlocked').exists()).toBe(true)
  })

  it('starts the maximum climate from the topbar icon', async () => {
    session.authenticated = true
    vehicle.active = { id: 7 }
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, climateOn: false, isLocked: true }
    const wrapper = await mountAt('/')

    await wrapper.find('.topbar-status--climate').trigger('click')
    await flushPromises()

    expect(climateRun.startMax).toHaveBeenCalledWith('FAKEVN00000000001')
  })

  it('asks before switching climate off when its topbar icon is tapped while on', async () => {
    session.authenticated = true
    vehicle.active = { id: 7 }
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, climateOn: true, isLocked: true }
    const wrapper = await mountAt('/')
    climateRun.fetchRun.mockClear()

    await wrapper.find('.topbar-status--climate').trigger('click')
    await flushPromises()

    expect(vehicleCommand.send).not.toHaveBeenCalled()
    const confirm = wrapper.find('[data-test="climate-stop-confirm"]')
    expect(confirm.exists()).toBe(true)

    await confirm.trigger('click')
    await flushPromises()

    expect(vehicleCommand.send).toHaveBeenCalledWith('FAKEVN00000000001', 'climate', 'off')
    expect(climateRun.fetchRun).toHaveBeenCalledWith('FAKEVN00000000001')
  })

  it('locks the car immediately from the red unlocked icon', async () => {
    session.authenticated = true
    vehicle.active = { id: 7 }
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, climateOn: false, isLocked: false }
    const wrapper = await mountAt('/')

    expect(wrapper.find('.topbar-status--unlocked').exists()).toBe(true)
    await wrapper.find('.topbar-status--lock').trigger('click')
    await flushPromises()

    expect(vehicleCommand.send).toHaveBeenCalledWith('FAKEVN00000000001', 'lock', 'True')
    expect(wrapper.find('[data-test="unlock-confirm"]').exists()).toBe(false)
  })

  it('asks before unlocking a locked car from the green icon', async () => {
    session.authenticated = true
    vehicle.active = { id: 7 }
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, climateOn: false, isLocked: true }
    const wrapper = await mountAt('/')

    await wrapper.find('.topbar-status--lock').trigger('click')
    await flushPromises()

    expect(vehicleCommand.send).not.toHaveBeenCalled()
    const confirm = wrapper.find('[data-test="unlock-confirm"]')
    expect(confirm.exists()).toBe(true)

    await confirm.trigger('click')
    await flushPromises()

    expect(vehicleCommand.send).toHaveBeenCalledWith('FAKEVN00000000001', 'lock', 'False')
  })

  it('shows both indicators while the car is charging', async () => {
    session.authenticated = true
    vehicle.active = { id: 7 }
    live.state!.activeVin = 'FAKEVN00000000001'
    vehicle.status = { isAvailable: true, climateOn: true, isLocked: true }
    const wrapper = await mountAt('/')

    expect(wrapper.findAll('.topbar-status')).toHaveLength(2)
    expect(wrapper.find('.topbar-status--active font-awesome-icon-stub').attributes('icon')).toBe(
      'snowflake',
    )
    expect(wrapper.find('.topbar-status--locked').exists()).toBe(true)
  })

  // The car's data being fetched shows as a line under the bar while the menu is shut; the open
  // menu has its Refresh button for that.
  it('shows the fetch line only while the menu is shut', async () => {
    const wrapper = await mountAt('/')
    expect(wrapper.find('.mobile-topbar .refresh-bar').exists()).toBe(false)

    await wrapper.find('.hamburger').trigger('click')

    expect(wrapper.find('.mobile-topbar .refresh-bar').exists()).toBe(true)
  })

  // The page's heading takes the room the app's car icon had: home is in the menu.
  it('gives the page heading the bar beside the menu button', async () => {
    const wrapper = await mountAt('/')

    const bar = wrapper.get('.mobile-topbar').element.children
    expect(bar[0]?.classList.contains('hamburger')).toBe(true)
    expect(bar[1]?.id).toBe('mobile-topbar-title')
  })
})

describe('App menu buttons', () => {
  // There is no footer: Settings sits with the menu's other buttons, before the account, and the
  // version closes the menu, on every screen size. Log out is in the account.
  it('holds Settings before the account and the version at the end', async () => {
    const wrapper = await mountAt('/')

    expect(wrapper.find('footer').exists()).toBe(false)
    const menu = wrapper.get('.sidebar-footer').element
    const settings = menu.querySelector('settings-button-stub')
    expect(settings?.nextElementSibling?.classList.contains('sidebar-account-btn')).toBe(true)
    expect(menu.lastElementChild?.tagName.toLowerCase()).toBe('app-meta-stub')
    expect(wrapper.find('.sidebar-logout-btn').exists()).toBe(false)
  })

  it('names the account on its button and opens it', async () => {
    const wrapper = await mountAt('/')
    const account = wrapper.get('.sidebar-account-btn')
    expect(account.text()).toBe('demo')
    expect(wrapper.get('account-modal-stub').attributes('open')).toBe('false')

    await account.trigger('click')

    expect(wrapper.get('account-modal-stub').attributes('open')).toBe('true')
  })
})

describe('App status row', () => {
  // The car's connection, Refresh and the data's age share one row in the menu, and the separate
  // fetched and recorded lines are gone.
  it('shows one status row instead of the separate lines', async () => {
    const wrapper = await mountAt('/')

    expect(wrapper.findAll('sidebar-status-stub')).toHaveLength(1)
    expect(wrapper.text()).not.toContain('common.recorded')
    expect(wrapper.text()).not.toContain('common.fetched')
  })
})

describe('App menu', () => {
  it('lists the charge history for a car that plugs in', async () => {
    vehicle.type = 'bev'
    const wrapper = await mountAt('/')

    expect(wrapper.find('.sidebar-nav a[href="/charge-history"]').exists()).toBe(true)
  })

  // A plain hybrid never charges from a plug.
  it('leaves the charge history out for a plain hybrid', async () => {
    vehicle.type = 'hev'
    const wrapper = await mountAt('/')

    expect(wrapper.find('.sidebar-nav a[href="/charge-history"]').exists()).toBe(false)
    vehicle.type = 'bev'
  })

  // Nothing of the server's log files is saved for offline use.
  it('leaves the log viewer out without the server, and lists it again once it is back', async () => {
    setBrowserOnline(false)
    const wrapper = await mountAt('/')
    expect(wrapper.find('.sidebar-nav a[href="/logs"]').exists()).toBe(false)

    vi.restoreAllMocks()
    resetConnection()
    await wrapper.vm.$nextTick()
    expect(wrapper.find('.sidebar-nav a[href="/logs"]').exists()).toBe(true)
  })
})

describe('App live updates', () => {
  afterEach(() => {
    session.authenticated = false
    vehicle.active = null
    signalR.start.mockClear()
  })

  // The vehicle store starts from the car this browser saved, so the car and the session are
  // there before anything changes; live updates must start all the same.
  it('starts for a car and a session that are there from the start', async () => {
    session.authenticated = true
    vehicle.active = { id: 7 }

    await mountAt('/')

    expect(signalR.start).toHaveBeenCalledWith(7)
  })

  it('does not start without a session', async () => {
    vehicle.active = { id: 7 }

    await mountAt('/')

    expect(signalR.start).not.toHaveBeenCalled()
  })

  it('hands a changed climate run on to the climate run store', async () => {
    await mountAt('/')

    signalR.callbacks?.onClimateRunChanged?.(7)

    expect(climateRun.onChanged).toHaveBeenCalledWith(7)
  })
})

describe('App routed page', () => {
  afterEach(() => {
    live.state!.activeVin = null
    live.state!.switchCount = 0
  })

  async function mountCounting() {
    let mounts = 0
    const Counted = defineComponent({
      mounted: () => {
        mounts += 1
      },
      render: () => null,
    })
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/', component: Counted }],
    })
    await router.push('/')
    mount(App, {
      global: {
        plugins: [i18n, router],
        stubs: {
          FontAwesomeIcon: true,
          AppMeta: true,
          SettingsButton: true,
          AccountModal: true,
          UserAvatar: true,
          SidebarStatus: true,
          NotificationPanel: true,
          DemoBanner: true,
          PwaInstallModal: true,
        },
      },
    })
    await flushPromises()
    return () => mounts
  }

  // After a sign-in the vehicle list arrives once the page is already up: a one-car install must
  // not mount it a second time for that.
  it('mounts the page once when the car becomes known after a sign-in', async () => {
    const mounts = await mountCounting()

    live.state!.activeVin = 'FAKEVN00000000001'
    await flushPromises()

    expect(mounts()).toBe(1)
  })

  it('mounts the page afresh when the user picks another car', async () => {
    live.state!.activeVin = 'FAKEVN00000000001'
    const mounts = await mountCounting()

    live.state!.activeVin = 'FAKEVN00000000002'
    live.state!.switchCount += 1
    await flushPromises()

    expect(mounts()).toBe(2)
  })
})

describe('App car status', () => {
  afterEach(() => {
    session.authenticated = false
    vehicle.active = null
    vehicle.status = null
    gateway.signedIn = null
  })

  async function statusProps() {
    session.authenticated = true
    vehicle.active = { id: 7 }
    const wrapper = await mountAt('/')
    await flushPromises()
    return wrapper.findComponent({ name: 'SidebarStatus' }).props()
  }

  it('shows a car that is offline on opening as offline straight away', async () => {
    vehicle.status = { isAvailable: false }
    gateway.signedIn = true

    expect(await statusProps()).toMatchObject({ available: false, gatewaySignedOut: false })
  })

  // No car sends anything while the gateway cannot sign in, so that is what the app says.
  it('passes on that the MG sign-in failed', async () => {
    vehicle.status = { isAvailable: false }
    gateway.signedIn = false

    expect(await statusProps()).toMatchObject({ gatewaySignedOut: true })
  })
})
