import { Link } from 'react-router-dom'
import { formatMoney } from '../lib/format'
import type { TotalLimitProgress } from '../lib/totalLimit'
import { Card } from './ui/Card'

export function DashboardTotalLimit({
  progress,
  currency,
}: {
  progress: TotalLimitProgress
  currency: string
}) {
  const pct = Math.min(100, Math.max(0, progress.percentUsed))
  const barClass = progress.overLimit
    ? 'bg-red-500'
    : progress.nearLimit
      ? 'bg-amber-500'
      : 'bg-brand-500'
  const textClass = progress.overLimit
    ? 'text-red-600'
    : progress.nearLimit
      ? 'text-amber-700'
      : 'text-slate-500'

  return (
    <Card
      className={
        progress.overLimit
          ? 'border-red-200 bg-gradient-to-br from-white to-red-50/80'
          : progress.nearLimit
            ? 'border-amber-200 bg-gradient-to-br from-white to-amber-50/70'
            : undefined
      }
    >
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 className="text-base font-semibold text-slate-900">Общий лимит периода</h2>
        <Link
          to="/settings?tab=categories"
          className="text-sm font-medium text-brand-700 hover:text-brand-800"
        >
          Настроить
        </Link>
      </div>
      <p className="mt-2 text-sm tabular-nums text-slate-700">
        <span className="font-semibold text-slate-900">
          {formatMoney(progress.spent, currency)}
        </span>
        <span className="text-slate-400"> / {formatMoney(progress.limitAmount, currency)}</span>
      </p>
      <div className="mt-3 h-2 overflow-hidden rounded-full bg-slate-100">
        <div
          className={`h-full rounded-full transition-all duration-500 ${barClass}`}
          style={{ width: `${pct}%` }}
        />
      </div>
      <p className={`mt-1.5 text-xs ${textClass}`}>
        {progress.percentUsed}% лимита
        {progress.overLimit
          ? ` · превышен на ${formatMoney(progress.spent - progress.limitAmount, currency)}`
          : ` · осталось ${formatMoney(progress.remaining, currency)}`}
      </p>
    </Card>
  )
}
