export const CURRENCIES = ['RSD', 'EUR', 'USD', 'GEL'] as const
export type CurrencyCode = (typeof CURRENCIES)[number]

export const currencyOptions = CURRENCIES.map((c) => ({ value: c, label: c }))
export type FamilyMemberRole = 'Head' | 'Assistant' | 'Member'
export type JoinRequestStatus = 'Pending' | 'Approved' | 'Rejected'
export type DebtDirection = 'OwedToUs' | 'WeOwe'

export interface BudgetSummary {
  income: number
  topUps: number
  plannedExpenses: number
  spent: number
  carryover: number
  remaining: number
  dailyBudgetAtStart: number
  dailyBudgetNow: number
  availableToday: number
  spentToday: number
  daysInPeriod: number
  daysPassed: number
  daysRemaining: number
  periodLabel: string
  periodId: string
  periodStart?: string
  periodEnd?: string
  canStartNewPeriod?: boolean
  currency: string
}

export interface Category {
  id: string
  name: string
  emoji?: string
  kind?: 'Expense' | 'Income'
}

export interface Transaction {
  id: string
  amount: number
  baseAmount: number
  currency: string
  kind?: 'Expense' | 'Income'
  date: string
  note?: string
  categoryId?: string
  categoryName?: string
  createdByName?: string
  createdAt: string
}

export interface CreateTransactionRequest {
  amount: number
  currency?: string
  categoryId?: string
  note?: string
  date?: string
  kind?: 'Expense' | 'Income'
}

export interface BudgetAlertPayload {
  message: string
  percentUsed: number
  thresholdPercent: number
  overBudget: boolean
}

export interface CategoryLimitAlertPayload {
  message: string
  categoryId: string
  categoryName: string
  percentUsed: number
  thresholdPercent: number
  overLimit: boolean
}

export interface TotalLimitAlertPayload {
  message: string
  percentUsed: number
  thresholdPercent: number
  overLimit: boolean
}

export interface CreateTransactionResponse {
  id: string
  kind: string
  budgetAlert?: BudgetAlertPayload | null
  categoryLimitAlert?: CategoryLimitAlertPayload | null
  totalLimitAlert?: TotalLimitAlertPayload | null
}

export interface RecurringExpense {
  id: string
  recurringExpenseId?: string
  name: string
  definitionAmount: number
  definitionCurrency: string
  chargeDayOfMonth: number
  categoryName?: string
  periodAmount?: number
  plannedBaseAmount?: number
  isPaid?: boolean
  isSkipped?: boolean
}

export interface OneOffExpense {
  id: string
  name: string
  amount: number
  currency: string
  baseAmount: number
  isPaid: boolean
}

export interface Income {
  id: string
  name: string
  amount: number
  currency: string
  sortOrder: number
  baseAmount?: number
}

export interface DebtEntry {
  id: string
  amount: number
  paidAmount?: number
  remainingAmount?: number
  currency: string
  description?: string
  isPaid: boolean
  createdAt: string
  direction?: DebtDirection
}

export interface DebtLeg {
  id: string
  direction: DebtDirection
  balance: number
  currency: string
  entries: DebtEntry[]
}

export interface Debt {
  id: string
  counterpartyName: string
  counterpartyUserId?: string
  direction: DebtDirection | 'Mutual'
  owedToUs?: number
  weOwe?: number
  balance: number
  netBalance?: number
  currency: string
  legs?: DebtLeg[]
  entries: DebtEntry[]
}

export interface SavingsResponse {
  balance: number
  baseCurrency?: string
  current: {
    plannedAmount: number
    plannedCurrency?: string
    plannedBaseAmount?: number
    actualAmount?: number
    actualBaseAmount?: number
    actualByCurrency?: SavingsAmountByCurrency[]
  }
  plans: SavingsEntry[]
  movements?: SavingsMovement[]
  goals: SavingsGoal[]
}

export interface SavingsMovement {
  id: string
  periodId: string
  periodLabel?: string
  amount: number
  currency: string
  createdAt: string
  createdByName?: string
}

export interface SavingsAmountByCurrency {
  amount: number
  currency: string
}

export interface SavingsGoal {
  id: string
  name: string
  targetAmount: number
  currency: string
  isCompleted: boolean
  progress: number
}

export interface SavingsEntry {
  id: string
  plannedAmount: number
  plannedCurrency?: string
  plannedBaseAmount?: number
  actualAmount: number
  actualBaseAmount?: number
  currency: string
  periodLabel?: string
  periodStart?: string
  periodEnd?: string
  actualByCurrency?: SavingsAmountByCurrency[]
}

export interface FamilyMember {
  id: string
  userId: string
  displayName: string
  username?: string
  role: FamilyMemberRole
  joinedAt: string
}

export interface JoinRequest {
  id: string
  userId: string
  displayName: string
  username?: string
  status: JoinRequestStatus
  createdAt: string
}

export interface FamilyInfo {
  isPersonal?: boolean
  contextName?: string | null
  inviteCode?: string | null
  myRole?: FamilyMemberRole
  members: FamilyMember[]
  joinRequests: JoinRequest[]
}

export interface BudgetContextInfo {
  id: string
  name: string
  isPersonal: boolean
  periodStartDay: number
  baseCurrency: string
  inviteCode?: string
}

export interface UserProfile {
  id: string
  displayName: string
  username?: string
  avatarUrl?: string
  activeContextId?: string
  activeContextName?: string
}

export interface AppSettings {
  baseCurrency: string
  periodStartDay: number
  contextName: string
  isPersonal: boolean
  myRole?: FamilyMemberRole
  canManagePlan?: boolean
  canManageFamilySettings?: boolean
  categories?: { id: string; name: string; kind?: string; sortOrder?: number }[]
}

export type ReminderAudience = 'Self' | 'Family'
export type ReminderKind =
  | 'Custom'
  | 'DailyBalance'
  | 'BudgetAlert'
  | 'EveningCheckIn'
  | 'PeriodEnding'
  | 'UnpaidDebts'
  | 'UnpaidPlanned'

export interface ReminderDaySlot {
  day: number
  enabled: boolean
  timeUtc?: string | null
  timeLocal?: string | null
}

export interface ReminderSchedule {
  sameTimeEveryDay: boolean
  timeZoneId?: string | null
  days: ReminderDaySlot[]
}

export interface TransactionPage {
  periodId: string
  items: Transaction[]
  nextOffset: number | null
}

export interface TransactionTotals {
  categories: { categoryId: string | null; name: string | null; spent: number }[]
  days: { date: string; net: number }[]
}

export interface ExpenseReport {
  from: string
  to: string
  baseCurrency: string
  totalBaseAmount: number
  totalEurAmount: number | null
  categories: {
    categoryId: string | null
    name: string
    baseAmount: number
    eurAmount: number | null
  }[]
}

export interface Reminder {
  id: string
  kind: ReminderKind
  message?: string | null
  timeUtc?: string | null
  schedule?: ReminderSchedule | null
  thresholdPercents?: number[]
  audience: ReminderAudience
  isEnabled: boolean
  isStandard?: boolean
  createdByUserId: string
  createdByName?: string
  canEdit: boolean
  createdAtUtc: string
  updatedAtUtc: string
}

export interface CategorySpendingLimit {
  id: string
  categoryId: string
  categoryName: string
  limitAmount: number
  thresholdPercents: number[]
  audience: ReminderAudience
  isEnabled: boolean
  createdByUserId: string
  createdByName?: string
  canEdit: boolean
  createdAtUtc: string
  updatedAtUtc: string
}

export interface TotalSpendingLimit {
  id: string
  limitAmount: number
  thresholdPercents: number[]
  audience: ReminderAudience
  isEnabled: boolean
  createdByUserId: string
  createdByName?: string
  canEdit: boolean
  /** Server-side progress; null when the limit is disabled. */
  spent?: number | null
  percentUsed?: number | null
  createdAtUtc: string
  updatedAtUtc: string
}

export interface PeriodListItem {
  id: string
  label: string
  startDate: string
  endDate: string
  isClosed: boolean
  isActive: boolean
  income?: number | null
  topUps?: number | null
  plannedExpenses?: number | null
  spent?: number | null
  remaining?: number | null
  transactionCount?: number | null
  closedAt?: string | null
  currency: string
}

export interface PeriodCategoryBreakdown {
  name: string
  amount: number
  count: number
}

export interface PeriodDailyBreakdown {
  date: string
  spent: number
  topUps: number
}

export interface PeriodHistoryDetail {
  id: string
  label: string
  startDate: string
  endDate: string
  isClosed: boolean
  isActive: boolean
  income: number
  topUps: number
  plannedExpenses: number
  spent: number
  remaining: number
  dailyBudget: number
  daysInPeriod: number
  transactionCount: number
  expenseCount: number
  incomeCount: number
  closedAt?: string | null
  currency: string
  byCategory: PeriodCategoryBreakdown[]
  byDay: PeriodDailyBreakdown[]
}

export interface StartNewPeriodResponse {
  periodId: string
  periodLabel: string
  startDate: string
  endDate: string
}

export interface ReconciliationAmount {
  currency: string
  amount: number
}

export interface ReconciliationLine {
  key: string
  label: string
  isManual: boolean
  entryId?: string
  amounts: ReconciliationAmount[]
}

export interface ReconciliationSide {
  lines: ReconciliationLine[]
  totals: ReconciliationAmount[]
  totalBase: number
}

export interface ReconciliationSummary {
  ledgerIncome: number
  ledgerExpenses: number
  ledgerTotal: number
  assetTotal: number
  obligationTotal: number
  actualTotal: number
  difference: number
}

export interface ReconciliationManualEntry {
  id: string
  name: string
  amount: number
  currency: string
}

export interface ReconciliationManualInput {
  assetItems: ReconciliationManualEntry[]
  obligationItems: ReconciliationManualEntry[]
}

export interface ReconciliationView {
  periodId: string
  periodLabel: string
  baseCurrency: string
  canEdit: boolean
  assets: ReconciliationSide
  obligations: ReconciliationSide
  summary: ReconciliationSummary
  manual: ReconciliationManualInput
}
