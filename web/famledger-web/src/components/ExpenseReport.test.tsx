// @vitest-environment jsdom

import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { expect, it, vi } from 'vitest'
import { formatMoney } from '../lib/format'
import { ExpenseReport } from './ExpenseReport'

it('runs only for a valid submitted range, defaults to the local day and shows EUR once', async () => {
  const fetchReport = vi.fn().mockResolvedValue(new Response(JSON.stringify({
    from: '2026-11-14',
    to: '2026-11-30',
    baseCurrency: 'EUR',
    totalBaseAmount: 50,
    totalEurAmount: null,
    categories: [{ categoryId: 'groceries', name: 'Продукты', baseAmount: 50, eurAmount: null }],
  })))
  vi.stubGlobal('fetch', fetchReport)
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  vi.setSystemTime(new Date(2026, 10, 30, 0, 30))
  const container = document.createElement('div')
  document.body.append(container)
  const root = createRoot(container)
  const client = new QueryClient()

  try {
    await act(async () => {
      root.render(<QueryClientProvider client={client}><ExpenseReport /></QueryClientProvider>)
    })
    const [from, to] = container.querySelectorAll<HTMLInputElement>('input[type="date"]')
    const submit = container.querySelector<HTMLButtonElement>('button[type="submit"]')!

    await act(async () => submit.click())
    expect(fetchReport).not.toHaveBeenCalled()

    await act(async () => {
      setDate(from!, '2026-11-14')
      setDate(to!, '2026-11-13')
      submit.click()
    })
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('не раньше даты начала')
    expect(fetchReport).not.toHaveBeenCalled()

    await act(async () => setDate(to!, ''))
    expect(fetchReport).not.toHaveBeenCalled()
    await act(async () => submit.click())
    await act(async () => {
      await vi.waitUntil(() => client.getMutationCache().getAll()[0]?.state.status === 'success')
    })
    expect(fetchReport).toHaveBeenCalledOnce()
    expect(fetchReport.mock.calls[0]?.[0]).toContain('/api/reports/expenses?from=2026-11-14&to=2026-11-30')
    const row = container.querySelector('li')
    expect(row?.textContent).toContain('Продукты')
    expect([...row!.querySelectorAll('p')].map((amount) => amount.textContent)).toEqual([formatMoney(50, 'EUR')])
  } finally {
    await act(async () => root.unmount())
    container.remove()
    client.clear()
    vi.unstubAllGlobals()
    vi.useRealTimers()
  }
})

function setDate(input: HTMLInputElement, date: string) {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, date)
  input.dispatchEvent(new Event('input', { bubbles: true }))
}
