import { describe, expect, it } from 'vitest'

import { change, count, DASH, date, daysAgoUtc, money, percent, ratio, titleCase, todayUtc } from './format'

describe('money', () => {
  it('uses Indian digit grouping', () => {
    expect(money(1234567)).toBe('₹12,34,567')
  })

  it('renders a dash for null', () => {
    expect(money(null)).toBe(DASH)
    expect(money(undefined)).toBe(DASH)
  })

  it('can show paise when precise', () => {
    expect(money(1234.5, true)).toBe('₹1,234.50')
  })
})

describe('ratios and percentages', () => {
  it('renders ROAS with a multiplication sign', () => {
    expect(ratio(2.5)).toBe('2.50×')
  })

  it('treats zero denominators as a dash, not infinity', () => {
    expect(ratio(null)).toBe(DASH)
    expect(percent(null)).toBe(DASH)
  })

  it('converts fractions to percentages', () => {
    expect(percent(0.0512)).toBe('5.12%')
    expect(percent(0.333333, 1)).toBe('33.3%')
  })
})

describe('changes', () => {
  it('never shows a percentage when the previous value is zero (null)', () => {
    expect(change(null)).toBe(DASH)
  })

  it('adds a sign for positive and negative changes', () => {
    expect(change(12.34)).toBe('+12.3%')
    expect(change(-4)).toBe('-4.0%')
  })
})

describe('dates and counts', () => {
  it('formats ISO dates as 28 Nov 2026 in UTC', () => {
    expect(date('2026-11-28')).toBe('28 Nov 2026')
  })

  it('shows a dash for a missing date', () => {
    expect(date(null)).toBe(DASH)
  })

  it('groups thousands', () => {
    expect(count(1234567)).toBe('12,34,567')
  })

  it('builds UTC ISO days', () => {
    expect(todayUtc()).toMatch(/^\d{4}-\d{2}-\d{2}$/)
    expect(daysAgoUtc(1) < todayUtc()).toBe(true)
  })

  it('title-cases hyphenated values', () => {
    expect(titleCase('last-touch')).toBe('Last-Touch')
  })
})
