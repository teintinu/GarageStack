import { describe, expect, it } from 'vitest'
import { priceStats } from '@/utils/priceStats'

describe('priceStats', () => {
  it('returns null without prices', () => {
    expect(priceStats([])).toBeNull()
  })

  it('ignores free charges (zero) in the averages', () => {
    const stats = priceStats([0, 1, 2, 3])
    expect(stats).toMatchObject({ min: 1, median: 2, max: 3, count: 3 })
    expect(priceStats([0, 0])).toBeNull()
  })

  it('computes min, median and max for uneven and even counts', () => {
    expect(priceStats([1.2, 1.5, 1.8])).toMatchObject({
      min: 1.2,
      median: 1.5,
      max: 1.8,
      count: 3,
    })
    expect(priceStats([1, 2, 3, 4])?.median).toBe(2.5)
  })

  it('puts every value into a bucket, including the maximum at the end', () => {
    const stats = priceStats([1, 1.1, 1.2, 2.5, 3, 4])!
    expect(stats.buckets.reduce((sum, bucket) => sum + bucket.count, 0)).toBe(6)
    expect(stats.buckets[0]!.low).toBe(1)
    expect(stats.buckets[stats.buckets.length - 1]?.high).toBe(4)
  })

  it('collapses identical values into one bucket', () => {
    expect(priceStats([2, 2, 2])?.buckets).toEqual([{ low: 2, high: 2, count: 3 }])
  })
})
