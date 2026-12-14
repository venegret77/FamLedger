import { useMemo, useState } from 'react'
import {
  useCategories,
  useCategoryLimits,
  useTotalLimit,
  useCreateTransaction,
  useDashboard,
  usePermissions,
  useStartNewPeriod,
  useTransactionTotals,
} from '../api/hooks'
import { Card, CardTitle } from '../components/ui/Card'
import { Button } from '../components/ui/Button'
import { Input, Select } from '../components/ui/Input'
import { EmptyState, PageHeader, Spinner, Tabs } from '../components/ui/Tabs'
import { StatCard } from '../components/ui/MoneyDisplay'
import { MobileMoreMenu } from '../components/layout/Navigation'
import { useConfirmDialog } from '../components/ui/ConfirmDialog'
import { useToast } from '../components/ui/Toast'
import { DashboardCategorySpend } from '../components/DashboardCategorySpend'
import { DashboardTotalLimit } from '../components/DashboardTotalLimit'
import { buildTotalLimitProgress } from '../lib/totalLimit'
import { useCategorySpendRows } from '../hooks/useCategorySpendRows'
import { formatMoney } from '../lib/format'
import { currencyOptions } from '../api/types'
import type { FormEvent } from 'react'
import { ApiError } from '../api/client'

type TxMode = 'Expense' | 'Income'

export function DashboardPage() {
  const { showToast } = useToast()
  const { confirm } = useConfirmDialog()
  const { canManagePlan } = usePermissions()
  const { data: summary, isLoading, isError, refetch } = useDashboard()
  const { data: categories } = useCategories()
  const { data: transactionTotals } = useTransactionTotals()
  const { data: categoryLimits } = useCategoryLimits()
  const { data: totalLimit } = useTotalLimit()
  const createTransaction = useCreateTransaction()
  const startNewPeriod = useStartNewPeriod()
  const categoryRows = useCategorySpendRows(transactionTotals?.categories, categoryLimits)
  const totalProgress = buildTotalLimitProgress(totalLimit)

  const [mode, setMode] = useState<TxMode>('Expense')
  const [amount, setAmount] = useState('')
  const [expenseCurrency, setExpenseCurrency] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [note, setNote] = useState('')

  const currency = summary?.currency ?? 'RSD'
  const selectedCurrency = expenseCurrency || currency

  const filteredCategories = useMemo(() => {
    const kind = mode
    return (
      categories?.filter((c) => {
        const k = c.kind ?? 'Expense'
        return k === kind
      }) ?? []
    )
  }, [categories, mode])

  async function handleSubmit(event: FormEvent) {
    event.preventDefault()
    const parsed = Number.parseFloat(amount.replace(',', '.'))
    if (Number.isNaN(parsed) || parsed <= 0) return

    const result = await createTransaction.mutateAsync({
      amount: parsed,
      currency: selectedCurrency,
      categoryId: categoryId || undefined,
      note: note.trim() || undefined,
      kind: mode,
    })

    if (result.budgetAlert) {
      const lines = result.budgetAlert.message.split('\n')
      const title = lines[0] ?? 'Лимит бюджета'
      const message = lines.slice(1).join('\n') || undefined
      showToast({ title, message, tone: 'warning' })
    }

    if (result.categoryLimitAlert) {
      const lines = result.categoryLimitAlert.message.split('\n')
      const title = lines[0] ?? 'Лимит категории'
      const message = lines.slice(1).join('\n') || undefined
      showToast({ title, message, tone: 'warning' })
    }

    if (result.totalLimitAlert) {
      const lines = result.totalLimitAlert.message.split('\n')
      const title = lines[0] ?? 'Общий лимит'
      const message = lines.slice(1).join('\n') || undefined
      showToast({ title, message, tone: 'warning' })
    }

    setAmount('')
    setNote('')
  }

  async function handleStartNewMonth() {
    const ok = await confirm({
      title: 'Начать новый месяц?',
      message:
        'Текущий период будет закрыт: сохраним статистику для истории, все операции останутся. Откроется следующий месяц с постоянными расходами.',
      confirmText: 'Начать новый месяц',
      cancelText: 'Ещё подождать',
      variant: 'primary',
    })
    if (!ok) return

    try {
      const result = await startNewPeriod.mutateAsync()
      showToast({
        title: 'Новый месяц начат',
        message: result.periodLabel,
        tone: 'info',
      })
    } catch (err) {
      const message =
        err instanceof ApiError
          ? ((err.body as { message?: string } | null)?.message ?? err.message)
          : 'Не удалось закрыть период'
      showToast({ title: 'Ошибка', message, tone: 'warning' })
    }
  }

  if (isLoading) {
    return (
      <div className="flex justify-center py-20">
        <Spinner />
      </div>
    )
  }

  if (isError || !summary) {
    return (
      <EmptyState
        title="Не удалось загрузить сводку"
        description="Проверьте подключение к API и попробуйте снова."
        action={
          <Button variant="secondary" onClick={() => void refetch()}>
            Повторить
          </Button>
        }
      />
    )
  }

  const categoryOptions = [
    { value: '', label: 'Без категории' },
    ...filteredCategories.map((c) => ({
      value: c.id,
      label: c.emoji ? `${c.emoji} ${c.name}` : c.name,
    })),
  ]

  const breakdown = [
    { label: 'Доходы', amount: summary.income },
    ...(summary.topUps > 0
      ? [{ label: 'Пополнения', amount: summary.topUps }]
      : []),
    { label: 'План', amount: summary.plannedExpenses },
    { label: 'Факт', amount: summary.spent },
  ]

  const showStartMonth = canManagePlan && Boolean(summary.canStartNewPeriod)

  return (
    <div className="space-y-6">
      <PageHeader
        title="Главная"
        subtitle={summary.periodLabel || 'Текущий период'}
      />

      {showStartMonth && (
        <Card className="border-brand-200 bg-brand-50/60">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <div>
              <p className="font-semibold text-slate-900">Период почти закончился</p>
              <p className="mt-1 text-sm text-slate-600">
                Когда всё посчитано — закройте месяц. Новый период сам не начнётся.
              </p>
            </div>
            <Button
              onClick={() => void handleStartNewMonth()}
              loading={startNewPeriod.isPending}
              className="shrink-0"
            >
              Начать новый месяц
            </Button>
          </div>
        </Card>
      )}

      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
        <StatCard
          label="Остаток месяца"
          amount={summary.remaining}
          currency={currency}
          accent
          breakdown={breakdown}
        />
        <StatCard
          label="План на день"
          amount={summary.dailyBudgetAtStart}
          currency={currency}
          hint={`Среднее за ${summary.daysInPeriod} дн. · осталось ${summary.daysRemaining} дн.`}
        />
        <StatCard
          label="Доступно сегодня"
          amount={summary.availableToday}
          currency={currency}
          hint={`С учётом прошлых дней · сегодня потрачено ${formatMoney(summary.spentToday, currency)}`}
        />
      </div>

      <Card>
        <CardTitle>Быстрая операция</CardTitle>
        <form onSubmit={(e) => void handleSubmit(e)} className="mt-4 space-y-4">
          <Tabs
            tabs={[
              { id: 'Expense', label: 'Списание' },
              { id: 'Income', label: 'Пополнение' },
            ]}
            activeTab={mode}
            onChange={(id) => {
              setMode(id as TxMode)
              setCategoryId('')
            }}
          />
          <div className="grid gap-4 sm:grid-cols-3">
            <Input
              label="Сумма"
              type="text"
              inputMode="decimal"
              placeholder="0"
              value={amount}
              onChange={(e) => setAmount(e.target.value)}
              required
            />
            <Select
              label="Валюта"
              value={selectedCurrency}
              onChange={(e) => setExpenseCurrency(e.target.value)}
              options={currencyOptions}
            />
            <Select
              label="Категория"
              value={categoryId}
              onChange={(e) => setCategoryId(e.target.value)}
              options={categoryOptions}
            />
          </div>
          <Input
            label="Комментарий"
            placeholder={mode === 'Income' ? 'Откуда деньги?' : 'За что потратили?'}
            value={note}
            onChange={(e) => setNote(e.target.value)}
          />
          <Button
            type="submit"
            loading={createTransaction.isPending}
            className="w-full sm:w-auto"
          >
            {mode === 'Income' ? 'Добавить пополнение' : 'Добавить расход'}
          </Button>
        </form>
      </Card>

      {totalProgress && <DashboardTotalLimit progress={totalProgress} currency={currency} />}

      {categoryRows.length > 0 && (
        <DashboardCategorySpend rows={categoryRows} currency={currency} />
      )}

      <MobileMoreMenu />
    </div>
  )
}
