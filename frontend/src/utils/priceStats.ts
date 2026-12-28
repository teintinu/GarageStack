export interface PriceBucket {
  low: number
  high: number
  count: number
}

export interface PriceStats {
  min: number
  median: number
  max: number
  count: number
  buckets: PriceBucket[]
}

/** Minimum, median, maximum and a histogram of effective prices per kWh. */
export function priceStats(prices: readonly number[], maxBuckets = 6): PriceStats | null {
  const values = prices.filter((price) => Number.isFinite(price) && price > 0).sort((a, b) => a - b)
  if (values.length === 0) return null
  const min = values[0]!
  const max = values[values.length - 1]!
  const middle = Math.floor(values.length / 2)
  const median =
    values.length % 2 === 0 ? (values[middle - 1]! + values[middle]!) / 2 : values[middle]!

  let buckets: PriceBucket[]
  if (min === max) {
    buckets = [{ low: min, high: max, count: values.length }]
  } else {
    const bucketCount = Math.min(maxBuckets, Math.max(3, Math.ceil(Math.sqrt(values.length))))
    const width = (max - min) / bucketCount
    buckets = Array.from({ length: bucketCount }, (_, index) => ({
      low: min + index * width,
      high: index === bucketCount - 1 ? max : min + (index + 1) * width,
      count: 0,
    }))
    for (const value of values) {
      const index = Math.min(bucketCount - 1, Math.floor((value - min) / width))
      buckets[index]!.count += 1
    }
  }

  return { min, median, max, count: values.length, buckets }
}
