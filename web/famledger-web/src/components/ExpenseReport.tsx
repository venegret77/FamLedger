import { useId, useState, type FormEvent } from 'react'
import { useExpenseReport } from '../api/hooks'
import { formatMoney } from '../lib/format'
import { Button } from './ui/Button'
import { Card, CardTitle } from './ui/Card'
import { Input } from './ui/Input'
import { EmptyState } from './ui/Tabs'

const dateFormatter = new Intl.DateTimeFormat('ru-RU', { dateStyle: 'medium', timeZone: 'UTC' })
const latestDate = '9999-12-31'

function localToday() {
  const now = new Date()
  const month = String(now.getMonth() + 1).padStart(2, '0')
  const day = String(now.getDate()).padStart(2, '0')
  return `${now.getFullYear()}-${month}-${day}`
}

export function ExpenseReport() {
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [dateError, setDateError] = useState(false)
  const endDateHintId = useId()
  const report = useExpenseReport()
  const data = report.data

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!from || report.isPending) return

    const endDate = to || localToday()
    if (from > endDate) {
      setDateError(true)
      return
    }

    report.mutate({ from, to: endDate })
  }

  return (
    <div className="space-y-4">
      <Card>
        <CardTitle>Расходы по категориям</CardTitle>
        <form onSubmit={submit} className="mt-4 grid gap-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end">
          <Input
            label="С" type="date" max={latestDate} required value={from}
            onChange={(event) => {
              setFrom(event.target.value)
              setDateError(false)
            }}
          />
          <Input
            label="По (необязательно)" type="date" max={latestDate} value={to}
            aria-describedby={endDateHintId} aria-invalid={dateError}
            onChange={(event) => {
              setTo(event.target.value)
              setDateError(false)
            }}
          />
          <Button type="submit" loading={report.isPending}>Сформировать</Button>
        </form>
        <p id={endDateHintId} className="mt-2 text-xs text-slate-500">
          Если оставить дату окончания пустой, отчёт будет по сегодня включительно.
        </p>
        {dateError && (
          <p role="alert" className="mt-2 text-sm text-red-600">Дата окончания должна быть не раньше даты начала.</p>
        )}
        {report.isError && (
          <p role="alert" className="mt-2 text-sm text-red-600">Не удалось сформировать отчёт. Попробуйте ещё раз.</p>
        )}
      </Card>

      {data && (
        <section aria-label="Результат отчёта" aria-live="polite" className="space-y-4">
          <p className="text-sm text-slate-600">
            {dateFormatter.formatRange(new Date(data.from), new Date(data.to))}
          </p>
          {data.categories.length ? (
            <Card padding="none" className="overflow-hidden">
              <ul className="divide-y divide-slate-100">
                {data.categories.map((category) => (
                  <li key={category.categoryId ?? 'uncategorized'} className="flex items-center justify-between gap-4 px-5 py-3 text-sm">
                    <span className="min-w-0 break-words font-medium text-slate-900">{category.name}</span>
                    <ReportAmount amount={category.baseAmount} currency={data.baseCurrency} eur={category.eurAmount} />
                  </li>
                ))}
              </ul>
              <div className="flex items-center justify-between gap-4 border-t border-slate-200 bg-slate-50 px-5 py-3 text-sm">
                <span className="font-semibold text-slate-900">Итого</span>
                <ReportAmount amount={data.totalBaseAmount} currency={data.baseCurrency} eur={data.totalEurAmount} />
              </div>
            </Card>
          ) : (
            <EmptyState title="За эти даты расходов нет" />
          )}
        </section>
      )}
    </div>
  )
}

function ReportAmount({ amount, currency, eur }: { amount: number; currency: string; eur: number | null }) {
  return (
    <div className="shrink-0 text-right tabular-nums">
      <p className="font-semibold text-slate-900">{formatMoney(amount, currency)}</p>
      {eur !== null && <p className="text-xs text-slate-500">{formatMoney(eur, 'EUR')}</p>}
    </div>
  )
}
