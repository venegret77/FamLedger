import { useState, type FormEvent } from 'react'
import { ApiError } from '../api/client'
import { useDeleteTotalLimit, useSaveTotalLimit, useTotalLimit } from '../api/hooks'
import { formatMoney } from '../lib/format'
import { ThresholdEditor, normalizeThresholds } from './ThresholdEditor'
import { Button } from './ui/Button'
import { Card, CardDescription, CardTitle } from './ui/Card'
import { useConfirmDialog } from './ui/ConfirmDialog'
import { Input } from './ui/Input'
import { Badge } from './ui/Tabs'
import { useToast } from './ui/Toast'

const DEFAULT_THRESHOLDS = [25, 50, 75, 95]

function errorMessage(err: unknown, fallback: string) {
  return err instanceof ApiError
    ? ((err.body as { message?: string } | null)?.message ?? err.message)
    : fallback
}

export function TotalLimitCard({ currency }: { currency: string }) {
  const { confirm } = useConfirmDialog()
  const { showToast } = useToast()
  const { data: limit } = useTotalLimit()
  const save = useSaveTotalLimit()
  const remove = useDeleteTotalLimit()

  const [editing, setEditing] = useState(false)
  const [amount, setAmount] = useState('')
  const [thresholds, setThresholds] = useState<number[]>(DEFAULT_THRESHOLDS)
  const [enabled, setEnabled] = useState(true)

  function openForm() {
    setAmount(limit ? String(limit.limitAmount) : '')
    setThresholds(limit ? normalizeThresholds(limit.thresholdPercents ?? []) : [...DEFAULT_THRESHOLDS])
    setEnabled(limit?.isEnabled ?? true)
    setEditing(true)
  }

  async function handleSubmit(event: FormEvent) {
    event.preventDefault()
    const parsed = Number.parseFloat(amount.replace(',', '.'))
    if (Number.isNaN(parsed) || parsed <= 0) {
      showToast({
        title: 'Проверьте форму',
        message: 'Сумма лимита должна быть больше нуля.',
        tone: 'warning',
      })
      return
    }
    const normalized = normalizeThresholds(thresholds)
    if (normalized.length === 0) {
      showToast({
        title: 'Добавьте пороги',
        message: 'Нужен хотя бы один порог от 1 до 100%.',
        tone: 'warning',
      })
      return
    }

    try {
      await save.mutateAsync({
        limitAmount: parsed,
        thresholdPercents: normalized,
        isEnabled: enabled,
      })
      setEditing(false)
    } catch (err) {
      showToast({
        title: 'Ошибка',
        message: errorMessage(err, 'Не удалось сохранить лимит'),
        tone: 'warning',
      })
    }
  }

  async function handleDelete() {
    const accepted = await confirm({
      title: 'Удалить общий лимит?',
      message: 'Общий лимит на период будет удалён.',
    })
    if (!accepted) return
    try {
      await remove.mutateAsync()
    } catch (err) {
      showToast({
        title: 'Ошибка',
        message: errorMessage(err, 'Не удалось удалить лимит'),
        tone: 'warning',
      })
    }
  }

  return (
    <Card>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <div>
          <CardTitle>Общий лимит на период</CardTitle>
          <CardDescription>
            Все расходы периода, включая расходы без категории. Каждый порог уведомляет один
            раз за период.
          </CardDescription>
        </div>
        {!editing && !limit && <Button variant="secondary" onClick={openForm}>Задать лимит</Button>}
      </div>

      {editing && (
        <form
          className="mt-4 space-y-4 border-t border-slate-100 pt-4"
          onSubmit={(e) => void handleSubmit(e)}
        >
          <Input
            label={`Лимит (${currency})`}
            type="number"
            min={0.01}
            step="0.01"
            value={amount}
            onChange={(e) => setAmount(e.target.value)}
            required
          />
          <ThresholdEditor values={thresholds} onChange={setThresholds} />
          <label className="flex items-center gap-2 text-sm text-slate-700">
            <input
              type="checkbox"
              checked={enabled}
              onChange={(e) => setEnabled(e.target.checked)}
              className="size-4 rounded border-slate-300"
            />
            Уведомления включены
          </label>
          <div className="flex flex-wrap gap-2">
            <Button type="submit" loading={save.isPending}>
              Сохранить
            </Button>
            <Button type="button" variant="secondary" onClick={() => setEditing(false)}>
              Отмена
            </Button>
          </div>
        </form>
      )}

      {!editing && limit && (
        <div className="mt-4 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div className="min-w-0 space-y-1">
            <div className="flex flex-wrap items-center gap-2">
              <p className="font-medium text-slate-900">
                {formatMoney(limit.limitAmount, currency)}
              </p>
              {!limit.isEnabled && <Badge>Выкл</Badge>}
              {limit.audience === 'Family' && <Badge>Семья</Badge>}
            </div>
            <p className="text-sm text-slate-500">
              пороги {(limit.thresholdPercents ?? []).map((t) => `${t}%`).join(', ') || '—'}
            </p>
            {!limit.canEdit && limit.createdByName && (
              <p className="text-xs text-slate-400">Задал(а): {limit.createdByName}</p>
            )}
          </div>
          {limit.canEdit && (
            <div className="flex shrink-0 flex-wrap gap-2">
              <Button variant="secondary" size="sm" onClick={openForm}>
                Изменить
              </Button>
              <Button
                variant="ghost"
                size="sm"
                className="text-red-600"
                loading={remove.isPending}
                onClick={() => void handleDelete()}
              >
                Удалить
              </Button>
            </div>
          )}
        </div>
      )}
    </Card>
  )
}
