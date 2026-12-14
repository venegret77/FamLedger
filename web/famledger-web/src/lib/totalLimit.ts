import type { TotalSpendingLimit } from '../api/types'

/** Same thresholds as the bot's /stats: yellow from 75%, red at 100% and above. */
export const NEAR_LIMIT_PERCENT = 75
export const OVER_LIMIT_PERCENT = 100

export type TotalLimitProgress = {
  spent: number
  limitAmount: number
  percentUsed: number
  remaining: number
  overLimit: boolean
  nearLimit: boolean
}

/** Maps server-computed progress (GET /api/total-limit) to display state; no client-side recomputation. */
export function buildTotalLimitProgress(
  limit: TotalSpendingLimit | null | undefined,
): TotalLimitProgress | null {
  if (!limit || !limit.isEnabled || limit.limitAmount <= 0) return null
  if (limit.spent == null || limit.percentUsed == null) return null

  return {
    spent: limit.spent,
    limitAmount: limit.limitAmount,
    percentUsed: limit.percentUsed,
    remaining: Math.max(0, limit.limitAmount - limit.spent),
    overLimit: limit.percentUsed >= OVER_LIMIT_PERCENT,
    nearLimit: limit.percentUsed >= NEAR_LIMIT_PERCENT,
  }
}
