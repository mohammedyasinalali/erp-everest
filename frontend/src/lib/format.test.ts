import { describe, expect, it } from 'vitest'
import { formatDate, parseAmount } from './format'

describe('parseAmount', () => {
  it('accepts amounts with cents that floating point gets wrong', () => {
    // 19.99 * 100 is 1998.9999999999998, which the old check rejected.
    for (const value of ['19.99', '4.35', '1.13', '0.29', '0.07', '1249.99']) {
      expect(parseAmount(value)).toBe(Number(value))
    }
  })

  it('accepts whole numbers, one decimal and surrounding spaces', () => {
    expect(parseAmount('1500')).toBe(1500)
    expect(parseAmount('12.5')).toBe(12.5)
    expect(parseAmount('.5')).toBe(0.5)
    expect(parseAmount(' 250.00 ')).toBe(250)
  })

  it('rejects zero, negatives, more than two decimals and non-numbers', () => {
    for (const value of ['', '0', '0.00', '-5', '1.234', 'abc', '1,000', '1e3', '12.']) {
      expect(parseAmount(value)).toBeNull()
    }
  })
})

describe('formatDate', () => {
  it("shows a timestamp's day in the company's time zone, and a plain day as it is", () => {
    expect(formatDate('2026-12-26T21:20:00Z', 'en', { withYear: true })).toContain('27')
    expect(formatDate('2026-12-26', 'en', { withYear: true })).toContain('26')
  })
})
