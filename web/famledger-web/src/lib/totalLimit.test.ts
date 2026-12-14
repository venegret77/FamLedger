import { describe, expect, it } from 'vitest'
import { buildTotalLimitProgress } from './totalLimit'
import type { TotalSpendingLimit } from '../api/types'

function limit(partial: Partial<TotalSpendingLimit> = {}): TotalSpendingLimit {
  return {
    id: 'l1',
    limitAmount: 1000,
    thresholdPercents: [25, 50, 75, 95],
    audience: 'Self',
    isEnabled: true,
    createdByUserId: 'u1',
    canEdit: true,
    spent: 500,
    percentUsed: 50,
    createdAtUtc: '',
    updatedAtUtc: '',
    ...partial,
  }
}

describe('buildTotalLimitProgress', () => {
  it('uses server spent and percent', () => {
    const p = buildTotalLimitProgress(limit())
    expect(p?.spent).toBe(500)
    expect(p?.percentUsed).toBe(50)
    expect(p?.remaining).toBe(500)
    expect(p?.overLimit).toBe(false)
    expect(p?.nearLimit).toBe(false)
  })

  it('is near (yellow) from 75% and over (red) from 100%', () => {
    expect(buildTotalLimitProgress(limit({ spent: 740, percentUsed: 74 }))?.nearLimit).toBe(false)
    const near = buildTotalLimitProgress(limit({ spent: 750, percentUsed: 75 }))
    expect(near?.nearLimit).toBe(true)
    expect(near?.overLimit).toBe(false)
    const over = buildTotalLimitProgress(limit({ spent: 1200, percentUsed: 120 }))
    expect(over?.overLimit).toBe(true)
    expect(over?.remaining).toBe(0)
    expect(buildTotalLimitProgress(limit({ spent: 1000, percentUsed: 100 }))?.overLimit).toBe(true)
  })

  it('returns null without limit, when disabled, zero amount, or without server progress', () => {
    expect(buildTotalLimitProgress(null)).toBeNull()
    expect(buildTotalLimitProgress(undefined)).toBeNull()
    expect(buildTotalLimitProgress(limit({ isEnabled: false }))).toBeNull()
    expect(buildTotalLimitProgress(limit({ limitAmount: 0 }))).toBeNull()
    expect(buildTotalLimitProgress(limit({ spent: null, percentUsed: null }))).toBeNull()
  })
})
