import { describe, expect, it } from 'vitest'
import { allocateDiscount, percentToBasisPoints, previewTotals, totalDiscount } from './discount'
import { dhakaInputToIso, nowInDhakaInput, shiftDate, todayInDhaka } from './format'

describe('discount preview mirrors the server rule', () => {
  it('rounds an exact .5 up (87.5 -> 88)', () => {
    expect(totalDiscount(175, 5000)).toBe(88)
    expect(previewTotals(175, 50)).toEqual({ discount: 88, payable: 87 })
  })
  it('handles 15% and 0%/100%', () => {
    expect(previewTotals(29501, 15)).toEqual({ discount: 4425, payable: 25076 })
    expect(previewTotals(1000, 0)).toEqual({ discount: 0, payable: 1000 })
    expect(previewTotals(1000, 100)).toEqual({ discount: 1000, payable: 0 })
  })
  it('rejects bad percentages', () => {
    expect(percentToBasisPoints(-1)).toBeNull()
    expect(percentToBasisPoints(100.01)).toBeNull()
    expect(percentToBasisPoints(10.001)).toBeNull()
    expect(percentToBasisPoints(NaN)).toBeNull()
    expect(percentToBasisPoints(33.33)).toBe(3333)
  })
  it('splits discount across courses without losing a taka', () => {
    for (const fees of [[10000, 12500, 7001], [1, 1, 1], [3, 3, 3], [7, 11, 13]]) {
      for (const bp of [0, 1, 1500, 3333, 5000, 9999, 10000]) {
        const total = totalDiscount(fees.reduce((a, b) => a + b, 0), bp)
        const parts = allocateDiscount(fees, bp)
        expect(parts.reduce((a, b) => a + b, 0)).toBe(total)
        parts.forEach((p, i) => expect(p).toBeLessThanOrEqual(fees[i]))
      }
    }
  })
})

describe('Bangladesh time helpers', () => {
  it('computes the Dhaka calendar day, not the UTC day', () => {
    expect(todayInDhaka(new Date('2026-12-04T17:59:59Z'))).toBe('2026-12-04')
    expect(todayInDhaka(new Date('2026-12-04T18:00:00Z'))).toBe('2026-12-05')
  })
  it('formats "now" for a datetime-local input in Dhaka time', () => {
    expect(nowInDhakaInput(new Date('2026-12-05T08:30:45Z'))).toBe('2026-12-05T14:30')
  })
  it('attaches the +06:00 offset to input values', () => {
    expect(dhakaInputToIso('2026-12-05T14:30')).toBe('2026-12-05T14:30:00+06:00')
  })
  it('shifts dates across month boundaries', () => {
    expect(shiftDate('2026-12-01', -1)).toBe('2026-11-30')
    expect(shiftDate('2026-12-31', 1)).toBe('2027-01-01')
  })
})
