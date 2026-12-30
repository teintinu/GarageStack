import { onBeforeUnmount, onMounted, ref, watch, type Ref } from 'vue'

/** How far the finger has to travel after resistance before the gesture refreshes. */
export const PULL_TO_REFRESH_THRESHOLD = 72

export interface PullToRefreshOptions {
  /** Asks the car for fresh data. Called once, when the gesture is released past the threshold. */
  onRefresh: () => void
  /** Whether a refresh is allowed right now: server reachable, a car chosen, not already asking. */
  canRefresh?: () => boolean
}

/**
 * Pull down at the top of a scrollable area to refresh the car. Touch events are used instead of
 * pointer events so the browser's own overscroll can be stopped while the finger is moving; the
 * existing refresh bar shows the fetch afterwards.
 */
export function usePullToRefresh(target: Ref<HTMLElement | null>, options: PullToRefreshOptions) {
  const distance = ref(0)
  const pulling = ref(false)
  let startX = 0
  let startY = 0
  let tracking = false
  let travel = 0

  const maxDistance = PULL_TO_REFRESH_THRESHOLD * 1.5

  function reset() {
    tracking = false
    travel = 0
    distance.value = 0
    pulling.value = false
  }

  function touchStart(event: TouchEvent) {
    if (event.touches.length !== 1) {
      reset()
      return
    }
    const element = target.value
    if (!element || element.scrollTop > 0) {
      reset()
      return
    }
    const touch = event.touches[0]!
    startX = touch.clientX
    startY = touch.clientY
    tracking = true
    travel = 0
    distance.value = 0
    pulling.value = false
  }

  function touchMove(event: TouchEvent) {
    if (!tracking || event.touches.length !== 1) return
    const element = target.value
    if (!element || element.scrollTop > 0) {
      reset()
      return
    }
    const touch = event.touches[0]!
    const dy = touch.clientY - startY
    const dx = Math.abs(touch.clientX - startX)
    if (dy <= 0 || dx > dy) {
      if (dy <= 0) reset()
      return
    }
    if (event.cancelable) event.preventDefault()
    travel = Math.min(maxDistance, dy * 0.55)
    distance.value = travel
    pulling.value = travel > 0
  }

  function touchEnd() {
    if (!tracking) return
    const shouldRefresh = travel >= PULL_TO_REFRESH_THRESHOLD && (options.canRefresh?.() ?? true)
    reset()
    if (shouldRefresh) options.onRefresh()
  }

  function touchCancel() {
    reset()
  }

  let attached: HTMLElement | null = null

  function detach() {
    if (!attached) return
    attached.removeEventListener('touchstart', touchStart)
    attached.removeEventListener('touchmove', touchMove)
    attached.removeEventListener('touchend', touchEnd)
    attached.removeEventListener('touchcancel', touchCancel)
    attached = null
  }

  function attach(element: HTMLElement | null) {
    if (element === attached) return
    detach()
    if (!element) return
    attached = element
    element.addEventListener('touchstart', touchStart, { passive: true })
    element.addEventListener('touchmove', touchMove, { passive: false })
    element.addEventListener('touchend', touchEnd)
    element.addEventListener('touchcancel', touchCancel)
  }

  onMounted(() => attach(target.value))
  // The main content appears only after signing in: its ref first stays null.
  watch(target, (element) => attach(element), { flush: 'post' })
  onBeforeUnmount(detach)

  return { distance, pulling, threshold: PULL_TO_REFRESH_THRESHOLD }
}
