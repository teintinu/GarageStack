import { defineComponent, ref } from 'vue'
import { mount } from '@vue/test-utils'
import { describe, expect, it, vi } from 'vitest'
import { usePullToRefresh } from '../usePullToRefresh'

function touch(element: Element, type: string, clientX: number, clientY: number) {
  const event = new Event(type, { bubbles: true, cancelable: true })
  Object.defineProperty(event, 'touches', {
    value: type === 'touchend' || type === 'touchcancel' ? [] : [{ clientX, clientY }],
  })
  element.dispatchEvent(event)
}

function surface(canRefresh = true) {
  const onRefresh = vi.fn<() => void>()
  const wrapper = mount(
    defineComponent({
      setup() {
        const element = ref<HTMLElement | null>(null)
        usePullToRefresh(element, { onRefresh, canRefresh: () => canRefresh })
        return { element }
      },
      template: '<div ref="element"></div>',
    }),
  )
  return { onRefresh, element: wrapper.element as HTMLElement }
}

describe('usePullToRefresh', () => {
  it('refreshes after a downward pull past the threshold', () => {
    const { element, onRefresh } = surface()

    touch(element, 'touchstart', 50, 100)
    touch(element, 'touchmove', 50, 250)
    expect(onRefresh).not.toHaveBeenCalled()

    touch(element, 'touchend', 50, 250)
    expect(onRefresh).toHaveBeenCalledTimes(1)
  })

  it('does nothing for a short pull', () => {
    const { element, onRefresh } = surface()

    touch(element, 'touchstart', 50, 100)
    touch(element, 'touchmove', 50, 150)
    touch(element, 'touchend', 50, 150)

    expect(onRefresh).not.toHaveBeenCalled()
  })

  it('does not refresh when the page is scrolled or a refresh is not allowed', () => {
    const scrolled = surface()
    Object.defineProperty(scrolled.element, 'scrollTop', { value: 20, writable: true })
    touch(scrolled.element, 'touchstart', 50, 100)
    touch(scrolled.element, 'touchmove', 50, 250)
    touch(scrolled.element, 'touchend', 50, 250)
    expect(scrolled.onRefresh).not.toHaveBeenCalled()

    const unavailable = surface(false)
    touch(unavailable.element, 'touchstart', 50, 100)
    touch(unavailable.element, 'touchmove', 50, 250)
    touch(unavailable.element, 'touchend', 50, 250)
    expect(unavailable.onRefresh).not.toHaveBeenCalled()
  })
})
