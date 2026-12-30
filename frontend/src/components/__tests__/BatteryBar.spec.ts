import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import BatteryBar from '../BatteryBar.vue'

function render(value: number | null, charging: boolean, stopAt: number) {
  return mount(BatteryBar, {
    props: { value, charging, stopAt, label: 'Battery' },
  })
}

describe('BatteryBar', () => {
  it('fills to the state of charge and marks where the charge stops', () => {
    const wrapper = render(65, false, 80)

    expect(wrapper.find('.battery-bar__fill').attributes('width')).toBe('65')
    expect(wrapper.find('.battery-bar__stop').attributes('x1')).toBe('80')
    expect(wrapper.attributes('aria-valuenow')).toBe('65')
  })

  it('marks the end at 100% when the charge is not set to stop at 80%', () => {
    const wrapper = render(65, false, 100)

    expect(wrapper.find('.battery-bar__stop').attributes('x1')).toBe('100')
  })

  it('pulses while charging', () => {
    expect(render(65, true, 80).classes()).toContain('battery-bar--charging')
    expect(render(65, false, 80).classes()).not.toContain('battery-bar--charging')
  })

  it('clamps a value outside the battery range', () => {
    expect(render(120, false, 80).find('.battery-bar__fill').attributes('width')).toBe('100')
    expect(render(-5, false, 80).find('.battery-bar__fill').attributes('width')).toBe('0')
  })
})
