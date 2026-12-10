/**
 * Client-side preview of the server's discount rule (the server is always the source of truth):
 * total discount = total fee x percent / 100, rounded to whole taka, an exact .5 rounds UP (87.5 -> 88).
 * Pure integer maths in basis points so there is no floating-point drift.
 */
export function percentToBasisPoints(percent: number): number | null {
  if (!Number.isFinite(percent) || percent < 0 || percent > 100) return null
  const scaled = Math.round(percent * 100)
  if (Math.abs(percent * 100 - scaled) > 1e-6) return null // more than 2 decimals
  return scaled
}

export function totalDiscount(totalFee: number, basisPoints: number): number {
  return Math.floor((2 * totalFee * basisPoints + 10_000) / 20_000)
}

export function previewTotals(totalFee: number, percent: number): { discount: number; payable: number } | null {
  const bp = percentToBasisPoints(percent)
  if (bp === null) return null
  const discount = totalDiscount(totalFee, bp)
  return { discount, payable: totalFee - discount }
}

/** Largest-remainder split so the per-course discounts add up exactly to the total (mirrors the server). */
export function allocateDiscount(fees: number[], basisPoints: number): number[] {
  const total = totalDiscount(fees.reduce((a, b) => a + b, 0), basisPoints)
  const result = fees.map((fee) => Math.floor((fee * basisPoints) / 10_000))
  const remainders = fees.map((fee) => (fee * basisPoints) % 10_000)
  let leftover = total - result.reduce((a, b) => a + b, 0)
  const order = fees.map((_, i) => i).sort((a, b) => remainders[b] - remainders[a] || a - b)
  for (const i of order) {
    if (leftover <= 0) break
    result[i] += 1
    leftover -= 1
  }
  return result
}
