import { describe, it, expect, vi, beforeEach } from 'vitest'
import { nextTick, ref } from 'vue'
import { mount } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import en from '@/locales/en.json'
import ChargeCurrentLimitButton from '../ChargeCurrentLimitButton.vue'

const send = vi.fn<(...args: unknown[]) => Promise<boolean>>().mockResolvedValue(true)

vi.mock('@/composables/useVehicleCommand', () => ({
  useVehicleCommand: () => ({
    sending: ref(null),
    lastResult: ref(null),
    isPending: () => false,
    pendingState: () => null,
    send,
  }),
}))

const i18n = createI18n({ legacy: false, locale: 'en', messages: { en } })

function mountButton(props: Record<string, unknown> = {}) {
  return mount(ChargeCurrentLimitButton, {
    props: {
      vin: 'FAKEVN00000000001',
      limit: '16A',
      canSet: true,
      ...props,
    },
    global: {
      plugins: [i18n],
      stubs: { Teleport: true, FontAwesomeIcon: true },
    },
  })
}

describe('ChargeCurrentLimitButton', () => {
  beforeEach(() => send.mockClear())

  it('shows only the current limit, without a label', () => {
    const wrapper = mountButton()

    expect(wrapper.find('.charge-limit-button').text()).toBe('16A')
    expect(wrapper.find('.charge-limit-button').attributes('aria-label')).toContain('16A')
  })

  it('shows Max for the gateway value MAX', () => {
    expect(mountButton({ limit: 'Max' }).find('.charge-limit-button').text()).toBe('Max')
  })

  it('is hidden while the car has not reported a limit or does not take one', () => {
    expect(mountButton({ limit: null }).find('.charge-limit-button').exists()).toBe(false)
    expect(mountButton({ canSet: false }).find('.charge-limit-button').exists()).toBe(false)
  })

  it('opens a popup with the four speeds and marks the current one', async () => {
    const wrapper = mountButton({ limit: 'Max' })
    await wrapper.find('.charge-limit-button').trigger('click')

    expect(wrapper.text()).toContain(en.home.chargeSpeed)
    const options = wrapper.findAll('.modal-btn-group button[aria-pressed]')
    expect(options.map((button) => button.text())).toEqual(['6A', '8A', '16A', 'Max'])
    expect(options[3]!.attributes('aria-pressed')).toBe('true')
    expect(options[3]!.classes()).toContain('btn-success')
  })

  it('sends the chosen speed and closes once telemetry reports it', async () => {
    const wrapper = mountButton()
    await wrapper.find('.charge-limit-button').trigger('click')
    await wrapper.findAll('.modal-btn-group button[aria-pressed]')[1]!.trigger('click')

    const [vin, command, value, options] = send.mock.lastCall! as [
      string,
      string,
      string,
      {
        isConfirmed: (snapshot: { chargeCurrentLimit: string | null }) => boolean
        onConfirmed: () => void
      },
    ]
    expect([vin, command, value]).toEqual(['FAKEVN00000000001', 'charge-limit', '8A'])
    expect(options.isConfirmed({ chargeCurrentLimit: '8A' })).toBe(true)
    expect(options.isConfirmed({ chargeCurrentLimit: '16A' })).toBe(false)

    options.onConfirmed()
    await nextTick()
    expect(wrapper.text()).not.toContain(en.home.chargeSpeed)
  })

  it('closes without sending when the current speed is tapped', async () => {
    const wrapper = mountButton()
    await wrapper.find('.charge-limit-button').trigger('click')
    await wrapper.findAll('.modal-btn-group button[aria-pressed]')[2]!.trigger('click')

    expect(send).not.toHaveBeenCalled()
    expect(wrapper.text()).not.toContain(en.home.chargeSpeed)
  })
})
