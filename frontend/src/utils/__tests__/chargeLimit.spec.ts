import { describe, expect, it } from 'vitest'
import { autoStopSoc } from '@/utils/chargeLimit'

describe('charge limit', () => {
  it('stops just before the next whole percent', () => {
    expect(autoStopSoc(80)).toBe(80.9)
    expect(autoStopSoc(100)).toBe(100)
  })
})
