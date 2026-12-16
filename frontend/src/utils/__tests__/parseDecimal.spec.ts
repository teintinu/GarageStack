import { describe, expect, it } from 'vitest'
import { parseDecimalText } from '@/utils/parseDecimal'

describe('parseDecimalText', () => {
  it('accepts a comma and a dot as the decimal mark', () => {
    expect(parseDecimalText('1,5')).toBe(1.5)
    expect(parseDecimalText('1.5')).toBe(1.5)
    expect(parseDecimalText(' 2,25 ')).toBe(2.25)
  })

  it('uses the last separator as the decimal mark and drops the other', () => {
    expect(parseDecimalText('1.234,5')).toBe(1234.5)
    expect(parseDecimalText('1,234.5')).toBe(1234.5)
  })

  it('falls back for empty or invalid text', () => {
    expect(parseDecimalText('', 0)).toBe(0)
    expect(parseDecimalText('abc', 7)).toBe(7)
  })
})
