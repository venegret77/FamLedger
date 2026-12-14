using FamLedger.Api.Extensions;
using FamLedger.Interfaces.Services;
using FamLedger.Repository;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FamLedger.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public class BudgetController(
    AppDbContext db,
    IUserService userService,
    IBudgetPeriodService periodService,
    IBudgetCalculatorService calculator,
    IExpenseService expenseService,
    ICategoryService categoryService,
    IRecurringExpenseService recurringService,
    IOneOffExpenseService oneOffService,
    IIncomeService incomeService,
    IDebtService debtService,
    ISavingsService savingsService,
    IGoalService goalService,
    IExchangeRateService exchangeRateService,
    IBudgetAlertService budgetAlertService,
    ICategorySpendingLimitService categoryLimitService,
    ITotalSpendingLimitService totalLimitService,
    IReconciliationService reconciliationService,
    ILogger<BudgetController> logger) : ControllerBase
{
    private async Task<Domain.Entities.BudgetContext> GetActiveBudgetAsync(CancellationToken ct)
    {
        var user = await userService.GetByIdAsync(User.GetUserId(), ct)
            ?? throw new InvalidOperationException("User not found");
        if (user.ActiveContextId is null) throw new InvalidOperationException("No active context");
        return await db.BudgetContexts.FirstOrDefaultAsync(
            context => context.Id == user.ActiveContextId && context.Members.Any(member => member.UserId == user.Id), ct)
            ?? throw new InvalidOperationException("Context not found");
    }

    private async Task<(Domain.Entities.BudgetContext Context, Domain.Entities.BudgetPeriod Period)> GetActiveContextAsync(CancellationToken ct)
    {
        var context = await GetActiveBudgetAsync(ct);
        var period = await periodService.EnsureActivePeriodAsync(context, ct);
        return (context, period);
    }

    [HttpGet("dashboard/summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var summary = await calculator.CalculateAsync(context, period, today, ct);
        return Ok(new
        {
            summary.Income,
            summary.TopUps,
            summary.PlannedExpenses,
            summary.Spent,
            summary.Carryover,
            summary.Remaining,
            summary.DailyBudgetAtStart,
            summary.DailyBudgetNow,
            summary.AvailableToday,
            summary.SpentToday,
            summary.DaysInPeriod,
            summary.DaysPassed,
            summary.DaysRemaining,
            summary.PeriodLabel,
            summary.PeriodId,
            periodStart = period.StartDate,
            periodEnd = period.EndDate,
            canStartNewPeriod = FamLedger.Common.PeriodCloseRules.CanStartNewPeriod(period, today),
            currency = context.BaseCurrency
        });
    }

    [HttpGet("periods")]
    public async Task<IActionResult> ListPeriods(CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var list = await periodService.GetPeriodsAsync(context.Id, ct);
        return Ok(list.Select(p => new
        {
            p.Id,
            p.Label,
            startDate = p.StartDate,
            endDate = p.EndDate,
            p.IsClosed,
            p.IsActive,
            p.Income,
            p.TopUps,
            p.PlannedExpenses,
            p.Spent,
            p.Remaining,
            p.TransactionCount,
            closedAt = p.ClosedAt,
            currency = context.BaseCurrency
        }));
    }

    [HttpGet("periods/{periodId:guid}")]
    public async Task<IActionResult> PeriodHistory(Guid periodId, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var detail = await periodService.GetPeriodHistoryAsync(context.Id, periodId, ct);
        if (detail is null)
            return NotFound();

        return Ok(new
        {
            detail.Id,
            detail.Label,
            startDate = detail.StartDate,
            endDate = detail.EndDate,
            detail.IsClosed,
            detail.IsActive,
            detail.Income,
            detail.TopUps,
            detail.PlannedExpenses,
            detail.Spent,
            detail.Remaining,
            detail.DailyBudget,
            detail.DaysInPeriod,
            detail.TransactionCount,
            detail.ExpenseCount,
            detail.IncomeCount,
            closedAt = detail.ClosedAt,
            currency = context.BaseCurrency,
            byCategory = detail.ByCategory.Select(c => new { c.Name, c.Amount, c.Count }),
            byDay = detail.ByDay.Select(d => new { date = d.Date, d.Spent, d.TopUps })
        });
    }

    [HttpGet("reports/expenses")]
    public async Task<IActionResult> ExpenseReport(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromServices] IExpenseReportService reportService,
        CancellationToken ct)
    {
        if (from is null)
            return BadRequest(new { message = "Укажите дату начала." });

        var endDate = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (from.Value > endDate)
            return BadRequest(new { message = "Дата окончания должна быть не раньше даты начала." });

        var context = await GetActiveBudgetAsync(ct);
        return Ok(await reportService.GetAsync(context, from.Value, endDate, ct));
    }

    [HttpPost("periods/close")]
    public async Task<IActionResult> StartNewPeriod(CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        try
        {
            var newPeriod = await periodService.CloseActivePeriodAsync(context.Id, User.GetUserId(), ct);
            return Ok(new
            {
                periodId = newPeriod.Id,
                periodLabel = newPeriod.Label,
                startDate = newPeriod.StartDate,
                endDate = newPeriod.EndDate
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    public record AddTransactionRequest(
        decimal Amount,
        string Currency,
        Guid? CategoryId,
        string? Note,
        DateOnly? Date,
        string? Kind);

    [HttpGet("transactions")]
    public async Task<IActionResult> Transactions(
        [FromQuery] Guid? periodId, [FromQuery] int offset = 0, [FromQuery] int limit = 50, CancellationToken ct = default)
    {
        if (offset < 0 || limit is < 1 or > 100 || offset > int.MaxValue - limit)
            return BadRequest(new { message = "Неверные параметры страницы." });

        var (context, activePeriod) = await GetActiveContextAsync(ct);
        var targetPeriodId = activePeriod.Id;
        if (periodId is not null && periodId != activePeriod.Id)
        {
            var exists = await db.BudgetPeriods.AnyAsync(
                p => p.Id == periodId && p.ContextId == context.Id, ct);
            if (!exists)
                return NotFound();
            targetPeriodId = periodId.Value;
        }

        var list = await expenseService.GetPageAsync(targetPeriodId, offset, limit + 1, ct);
        return Ok(new
        {
            periodId = targetPeriodId,
            nextOffset = list.Count > limit ? (int?)(offset + limit) : null,
            items = list.Take(limit).Select(t =>
            {
                var category = t.Category?.ContextId == t.ContextId ? t.Category : null;
                return new
                {
                    t.Id,
                    t.Amount,
                    t.Currency,
                    t.BaseAmount,
                    Kind = t.Kind.ToString(),
                    t.Date,
                    t.Note,
                    categoryId = category?.Id,
                    categoryName = category?.Name,
                    createdByName = t.CreatedByUser.DisplayName ?? t.CreatedByUser.FirstName,
                    t.CreatedAt
                };
            })
        });
    }

    [HttpGet("transactions/totals")]
    public async Task<IActionResult> TransactionTotals(CancellationToken ct)
    {
        var (_, period) = await GetActiveContextAsync(ct);
        var transactions = db.Transactions.AsNoTracking().Where(t => t.PeriodId == period.Id
            && t.BaseAmount > -FamLedger.Common.FxConversion.MaxMoneyAmount
            && t.BaseAmount < FamLedger.Common.FxConversion.MaxMoneyAmount);
        var categories = await transactions.Where(t => t.Kind == Domain.Enums.TransactionKind.Expense)
            .GroupBy(t => new
            {
                CategoryId = t.Category != null && t.Category.ContextId == t.ContextId ? t.CategoryId : null,
                Name = t.Category != null && t.Category.ContextId == t.ContextId ? t.Category.Name : null
            })
            .Select(group => new { group.Key.CategoryId, group.Key.Name, Spent = group.Sum(t => Math.Round(t.BaseAmount, 4)) })
            .ToListAsync(ct);
        var days = await transactions.GroupBy(t => t.Date)
            .Select(group => new
            {
                Date = group.Key,
                Net = group.Sum(t => t.Kind == Domain.Enums.TransactionKind.Income
                    ? Math.Round(t.BaseAmount, 4) : -Math.Round(t.BaseAmount, 4))
            }).ToListAsync(ct);
        return Ok(new { categories, days });
    }

    [HttpPost("transactions")]
    public async Task<IActionResult> AddTransaction([FromBody] AddTransactionRequest request, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var kind = Domain.Enums.TransactionKind.Expense;
        if (!string.IsNullOrWhiteSpace(request.Kind)
            && (!Enum.TryParse(request.Kind, ignoreCase: true, out kind) || !Enum.IsDefined(kind)))
            return BadRequest(new { message = "Invalid kind" });

        var userId = User.GetUserId();
        Domain.Entities.Transaction tx;
        try
        {
            tx = await expenseService.AddAsync(
                context.Id, userId, request.Amount, request.Currency, request.CategoryId, request.Note, request.Date, kind, ct);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        BudgetAlertInfo? budgetAlert = null;
        CategoryLimitAlertInfo? categoryLimitAlert = null;
        TotalLimitAlertInfo? totalLimitAlert = null;
        if (kind == Domain.Enums.TransactionKind.Expense)
        {
            budgetAlert = await budgetAlertService.EvaluateAfterExpenseAsync(
                context.Id, userId, notifyViaTelegram: false, ct);

            // Расход уже сохранён: сбой проверки лимитов не должен превращать ответ в 500,
            // а отправку уведомлений не отменяем вместе с HTTP-запросом.
            try
            {
                var categoryAlerts = await categoryLimitService.EvaluateAfterExpenseAsync(
                    context.Id, userId, tx.CategoryId, notifyViaTelegram: true, CancellationToken.None);
                categoryLimitAlert = categoryAlerts.FirstOrDefault();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Category limit evaluation failed after expense {TransactionId}", tx.Id);
            }

            try
            {
                totalLimitAlert = await totalLimitService.EvaluateAfterExpenseAsync(
                    context.Id, userId, notifyViaTelegram: true, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Total limit evaluation failed after expense {TransactionId}", tx.Id);
            }
        }

        return Ok(new
        {
            tx.Id,
            Kind = tx.Kind.ToString(),
            budgetAlert = budgetAlert is null
                ? null
                : new
                {
                    budgetAlert.Message,
                    budgetAlert.PercentUsed,
                    budgetAlert.ThresholdPercent,
                    budgetAlert.OverBudget
                },
            categoryLimitAlert = categoryLimitAlert is null
                ? null
                : new
                {
                    categoryLimitAlert.Message,
                    categoryLimitAlert.CategoryId,
                    categoryLimitAlert.CategoryName,
                    categoryLimitAlert.PercentUsed,
                    categoryLimitAlert.ThresholdPercent,
                    categoryLimitAlert.OverLimit
                },
            totalLimitAlert = totalLimitAlert is null
                ? null
                : new
                {
                    totalLimitAlert.Message,
                    totalLimitAlert.PercentUsed,
                    totalLimitAlert.ThresholdPercent,
                    totalLimitAlert.OverLimit
                }
        });
    }

    [HttpDelete("transactions/{id:guid}")]
    public async Task<IActionResult> DeleteTransaction(Guid id, CancellationToken ct)
    {
        try
        {
            await expenseService.DeleteAsync(id, User.GetUserId(), ct);
            return Ok();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet("categories")]
    public async Task<IActionResult> Categories(CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var cats = await categoryService.GetByContextAsync(context.Id, ct);
        return Ok(cats.Select(c => new { c.Id, c.Name, Kind = c.Kind.ToString(), c.IsDefault, c.SortOrder }));
    }

    public record CategoryRequest(string Name);
    public record ReorderCategoriesRequest(Guid[] OrderedIds);

    [HttpPost("categories")]
    public async Task<IActionResult> CreateCategory([FromBody] CategoryRequest request, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var cat = await categoryService.CreateAsync(context.Id, request.Name, User.GetUserId(), ct);
        return Ok(new { cat.Id, cat.Name, Kind = cat.Kind.ToString(), cat.SortOrder });
    }

    [HttpPut("categories/reorder")]
    public async Task<IActionResult> ReorderCategories([FromBody] ReorderCategoriesRequest request, CancellationToken ct)
    {
        try
        {
            var (context, _) = await GetActiveContextAsync(ct);
            await categoryService.ReorderAsync(
                context.Id, User.GetUserId(), request.OrderedIds ?? [], ct);
            return Ok();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPatch("categories/{id:guid}")]
    public async Task<IActionResult> UpdateCategory(Guid id, [FromBody] CategoryRequest request, CancellationToken ct)
    {
        await categoryService.UpdateAsync(id, request.Name, User.GetUserId(), ct);
        return Ok();
    }

    [HttpDelete("categories/{id:guid}")]
    public async Task<IActionResult> DeleteCategory(Guid id, CancellationToken ct)
    {
        await categoryService.DeleteAsync(id, User.GetUserId(), ct);
        return Ok();
    }

    [HttpGet("plan/recurring")]
    public async Task<IActionResult> Recurring(CancellationToken ct)
    {
        var (_, period) = await GetActiveContextAsync(ct);
        var items = await recurringService.GetPeriodItemsAsync(period.Id, ct);
        return Ok(items.Select(i => new
        {
            i.Id,
            recurringExpenseId = i.RecurringExpenseId,
            i.IsPaid,
            i.IsSkipped,
            periodAmount = i.PlannedBaseAmount,
            i.PlannedBaseAmount,
            i.PaidAt,
            name = i.RecurringExpense.Name,
            chargeDayOfMonth = i.RecurringExpense.ChargeDayOfMonth,
            definitionAmount = i.RecurringExpense.DefinitionAmount,
            definitionCurrency = i.RecurringExpense.DefinitionCurrency
        }));
    }

    public record RecurringRequest(string Name, decimal Amount, string Currency, int ChargeDay);

    [HttpPost("plan/recurring")]
    public async Task<IActionResult> CreateRecurring([FromBody] RecurringRequest request, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var item = await recurringService.CreateAsync(context.Id, User.GetUserId(), request.Name, request.Amount, request.Currency, request.ChargeDay, ct);
        return Ok(new { item.Id });
    }

    [HttpPatch("plan/recurring/expenses/{recurringExpenseId:guid}")]
    public async Task<IActionResult> UpdateRecurring(Guid recurringExpenseId, [FromBody] RecurringRequest request, CancellationToken ct)
    {
        await recurringService.UpdateAsync(recurringExpenseId, User.GetUserId(), request.Name, request.Amount, request.Currency, request.ChargeDay, ct);
        return Ok();
    }

    [HttpPatch("plan/recurring/{id:guid}/toggle-paid")]
    public async Task<IActionResult> ToggleRecurringPaid(Guid id, CancellationToken ct)
    {
        await recurringService.TogglePaidAsync(id, User.GetUserId(), ct);
        return Ok();
    }

    [HttpPatch("plan/recurring/{id:guid}/toggle-skip")]
    public async Task<IActionResult> ToggleRecurringSkip(Guid id, CancellationToken ct)
    {
        await recurringService.ToggleSkippedAsync(id, User.GetUserId(), ct);
        return Ok();
    }

    [HttpDelete("plan/recurring/expenses/{recurringExpenseId:guid}")]
    public async Task<IActionResult> DeleteRecurring(Guid recurringExpenseId, CancellationToken ct)
    {
        await recurringService.DeleteAsync(recurringExpenseId, User.GetUserId(), ct);
        return Ok();
    }

    [HttpGet("plan/one-off")]
    public async Task<IActionResult> OneOff(CancellationToken ct)
    {
        var (_, period) = await GetActiveContextAsync(ct);
        var items = await oneOffService.GetByPeriodAsync(period.Id, ct);
        return Ok(items.Select(i => new { i.Id, i.Name, i.Amount, i.Currency, i.BaseAmount, i.IsPaid }));
    }

    public record OneOffRequest(string Name, decimal Amount, string Currency);

    [HttpPost("plan/one-off")]
    public async Task<IActionResult> CreateOneOff([FromBody] OneOffRequest request, CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        var item = await oneOffService.CreateAsync(context.Id, period.Id, User.GetUserId(), request.Name, request.Amount, request.Currency, ct);
        return Ok(new { item.Id });
    }

    [HttpPatch("plan/one-off/{id:guid}/toggle-paid")]
    public async Task<IActionResult> ToggleOneOffPaid(Guid id, CancellationToken ct)
    {
        await oneOffService.TogglePaidAsync(id, User.GetUserId(), ct);
        return Ok();
    }

    [HttpDelete("plan/one-off/{id:guid}")]
    public async Task<IActionResult> DeleteOneOff(Guid id, CancellationToken ct)
    {
        await oneOffService.DeleteAsync(id, User.GetUserId(), ct);
        return Ok();
    }

    [HttpGet("plan/incomes")]
    public async Task<IActionResult> Incomes(CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        var items = await incomeService.GetByContextAsync(context.Id, ct);
        var result = new List<object>();
        foreach (var i in items)
        {
            var baseAmount = i.Currency.Equals(context.BaseCurrency, StringComparison.OrdinalIgnoreCase)
                ? i.Amount
                : await exchangeRateService.ConvertToBaseAsync(
                    i.Amount, i.Currency, period.StartDate, context.Id, period.Id, ct);
            result.Add(new { i.Id, i.Name, i.Amount, i.Currency, i.SortOrder, baseAmount });
        }
        return Ok(result);
    }

    public record IncomeRequest(string Name, decimal Amount, string Currency);

    [HttpPost("plan/incomes")]
    public async Task<IActionResult> CreateIncome([FromBody] IncomeRequest request, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var item = await incomeService.CreateAsync(context.Id, User.GetUserId(), request.Name, request.Amount, request.Currency, ct);
        return Ok(new { item.Id });
    }

    [HttpPatch("plan/incomes/{id:guid}")]
    public async Task<IActionResult> UpdateIncome(Guid id, [FromBody] IncomeRequest request, CancellationToken ct)
    {
        await incomeService.UpdateAsync(id, User.GetUserId(), request.Name, request.Amount, request.Currency, ct);
        return Ok();
    }

    [HttpDelete("plan/incomes/{id:guid}")]
    public async Task<IActionResult> DeleteIncome(Guid id, CancellationToken ct)
    {
        await incomeService.DeleteAsync(id, User.GetUserId(), ct);
        return Ok();
    }

    [HttpGet("debts")]
    public async Task<IActionResult> Debts([FromQuery] bool hidePaid = false, CancellationToken ct = default)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var debts = await debtService.GetByContextAsync(context.Id, hidePaid: false, ct);

        var groups = debts
            .GroupBy(d => d.CounterpartyUserId is Guid userId
                ? $"user:{userId}"
                : $"name:{d.CounterpartyName.Trim().ToLowerInvariant()}")
            .Select(group =>
            {
                var legs = group.OrderBy(d => d.Direction).ToList();
                var first = legs[0];
                var mappedLegs = legs.Select(d =>
                {
                    var openEntries = d.Entries.Where(e => !e.IsPaid).ToList();
                    var legBalance = openEntries.Sum(e => e.RemainingAmount);
                    var direction = d.Direction == Domain.Enums.DebtDirection.TheyOwe ? "OwedToUs" : "WeOwe";
                    return new
                    {
                        d.Id,
                        direction,
                        balance = legBalance,
                        currency = openEntries.FirstOrDefault()?.Currency
                            ?? d.Entries.OrderByDescending(e => e.CreatedAt).FirstOrDefault()?.Currency
                            ?? context.BaseCurrency,
                        entries = d.Entries.OrderByDescending(e => e.CreatedAt).Select(e => new
                        {
                            e.Id,
                            e.Amount,
                            paidAmount = e.PaidAmount,
                            remainingAmount = e.RemainingAmount,
                            e.Currency,
                            e.Description,
                            e.IsPaid,
                            e.CreatedAt,
                            direction
                        })
                    };
                }).ToList();

                var owedToUs = mappedLegs.Where(l => l.direction == "OwedToUs").Sum(l => l.balance);
                var weOwe = mappedLegs.Where(l => l.direction == "WeOwe").Sum(l => l.balance);
                var netBalance = owedToUs - weOwe;
                var hasOwedToUs = owedToUs > 0;
                var hasWeOwe = weOwe > 0;
                var hasBothDirections = legs.Any(d => d.Direction == Domain.Enums.DebtDirection.TheyOwe)
                    && legs.Any(d => d.Direction == Domain.Enums.DebtDirection.WeOwe);
                var direction = hasOwedToUs && hasWeOwe
                    ? "Mutual"
                    : hasOwedToUs
                        ? "OwedToUs"
                        : hasWeOwe
                            ? "WeOwe"
                            : hasBothDirections
                                ? "Mutual"
                                : legs[0].Direction == Domain.Enums.DebtDirection.TheyOwe
                                    ? "OwedToUs"
                                    : "WeOwe";

                var currency = mappedLegs
                    .SelectMany(l => l.entries.Where(e => !e.IsPaid).Select(e => e.Currency))
                    .FirstOrDefault()
                    ?? mappedLegs.Select(l => l.currency).FirstOrDefault()
                    ?? context.BaseCurrency;

                return new
                {
                    id = group.Key,
                    counterpartyName = first.CounterpartyName,
                    counterpartyUserId = first.CounterpartyUserId,
                    direction,
                    owedToUs,
                    weOwe,
                    balance = Math.Abs(netBalance),
                    netBalance,
                    currency,
                    legs = mappedLegs,
                    entries = mappedLegs.SelectMany(l => l.entries).OrderByDescending(e => e.CreatedAt)
                };
            })
            .Where(g => !hidePaid || g.owedToUs > 0 || g.weOwe > 0)
            .OrderByDescending(g => Math.Abs(g.netBalance))
            .ThenBy(g => g.counterpartyName)
            .ToList();

        return Ok(groups);
    }

    public record DebtRequest(string CounterpartyName, Guid? CounterpartyUserId, Domain.Enums.DebtDirection Direction);
    public record DebtEntryRequest(decimal Amount, string Currency, string Description);
    public record DebtPaymentRequest(decimal Amount);

    [HttpPost("debts")]
    public Task<IActionResult> CreateDebt([FromBody] DebtRequest request, CancellationToken ct) =>
        MutateDebtAsync(async (contextId, userId) =>
        {
            var debt = await debtService.CreateAsync(
                contextId, userId, request.CounterpartyName, request.CounterpartyUserId, request.Direction, ct);
            return Ok(new { debt.Id });
        }, ct);

    [HttpPost("debts/{debtId:guid}/entries")]
    public Task<IActionResult> AddDebtEntry(Guid debtId, [FromBody] DebtEntryRequest request, CancellationToken ct) =>
        MutateDebtAsync(async (contextId, userId) =>
        {
            var entry = await debtService.AddEntryAsync(
                contextId, userId, debtId, request.Amount, request.Currency, request.Description, ct);
            return Ok(new { entry.Id });
        }, ct);

    [HttpPatch("debts/entries/{entryId:guid}/pay")]
    public Task<IActionResult> PayDebtEntry(Guid entryId, [FromBody] DebtPaymentRequest request, CancellationToken ct) =>
        MutateDebtAsync(async (contextId, userId) =>
        {
            await debtService.ApplyEntryPaymentAsync(contextId, userId, entryId, request.Amount, ct);
            return Ok();
        }, ct);

    [HttpPatch("debts/entries/{entryId:guid}/toggle-paid")]
    public Task<IActionResult> ToggleDebtPaid(Guid entryId, CancellationToken ct) =>
        MutateDebtAsync(async (contextId, userId) =>
        {
            await debtService.ToggleEntryPaidAsync(contextId, userId, entryId, ct);
            return Ok();
        }, ct);

    [HttpDelete("debts/{debtId:guid}")]
    public Task<IActionResult> DeleteDebt(Guid debtId, CancellationToken ct) =>
        MutateDebtAsync(async (contextId, userId) =>
        {
            await debtService.DeleteAsync(contextId, userId, debtId, ct);
            return Ok();
        }, ct);

    [HttpDelete("debts/entries/{entryId:guid}")]
    public Task<IActionResult> DeleteDebtEntry(Guid entryId, CancellationToken ct) =>
        MutateDebtAsync(async (contextId, userId) =>
        {
            await debtService.DeleteEntryAsync(contextId, userId, entryId, ct);
            return Ok();
        }, ct);

    private async Task<IActionResult> MutateDebtAsync(
        Func<Guid, Guid, Task<IActionResult>> mutate, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var user = await userService.GetByIdAsync(userId, ct);
        if (user?.ActiveContextId is not { } contextId) return NotFound();

        try
        {
            return await mutate(contextId, userId);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("savings")]
    public async Task<IActionResult> Savings(CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        var balance = await savingsService.GetTotalBalanceAsync(context.Id, ct);
        var entry = await savingsService.GetOrCreateForPeriodAsync(context.Id, period.Id, ct);
        var plans = await savingsService.GetPlansAsync(context.Id, ct);
        var movements = await savingsService.GetMovementsAsync(context.Id, ct);
        var goals = await goalService.GetByContextAsync(context.Id, ct);
        var currentPlan = plans.FirstOrDefault(p => p.Id == entry.Id);
        return Ok(new
        {
            balance,
            baseCurrency = context.BaseCurrency,
            current = new
            {
                plannedAmount = entry.PlannedAmount,
                plannedCurrency = entry.PlannedCurrency,
                plannedBaseAmount = currentPlan?.PlannedBaseAmount ?? 0,
                actualBaseAmount = currentPlan?.ActualBaseAmount ?? 0,
                actualByCurrency = currentPlan?.ActualByCurrency ?? []
            },
            plans = plans.Select(p => new
            {
                p.Id,
                p.PlannedAmount,
                p.PlannedCurrency,
                p.PlannedBaseAmount,
                actualAmount = p.ActualBaseAmount,
                actualBaseAmount = p.ActualBaseAmount,
                p.Currency,
                p.PeriodLabel,
                p.PeriodStart,
                p.PeriodEnd,
                actualByCurrency = p.ActualByCurrency
            }),
            movements = movements.Select(m => new
            {
                m.Id,
                m.PeriodId,
                m.PeriodLabel,
                m.Amount,
                m.Currency,
                m.CreatedAt,
                createdByName = m.CreatedByName
            }),
            goals = await Task.WhenAll(goals.Select(async g => new
            {
                g.Id,
                g.Name,
                g.TargetAmount,
                g.Currency,
                g.IsCompleted,
                Progress = await goalService.GetProgressFromSavingsAsync(
                    context.Id, g.Currency, balance, ct)
            }))
        });
    }

    public record SavingsDepositRequest(decimal Amount, string? Currency);
    public record SavingsWithdrawRequest(decimal Amount, string? Currency);
    public record SavingsPlanRequest(decimal PlannedAmount, string? Currency);
    public record GoalRequest(string Name, decimal TargetAmount, string? Currency);
    public record GoalContributeRequest(decimal Amount, string? Currency);

    [HttpPost("savings/deposit")]
    public async Task<IActionResult> Deposit([FromBody] SavingsDepositRequest request, CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        await savingsService.AddDepositAsync(
            context.Id,
            period.Id,
            request.Amount,
            request.Currency ?? context.BaseCurrency,
            User.GetUserId(),
            ct);
        await goalService.RefreshCompletionFromSavingsAsync(context.Id, ct);
        return Ok();
    }

    [HttpPost("savings/withdraw")]
    public async Task<IActionResult> Withdraw([FromBody] SavingsWithdrawRequest request, CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        try
        {
            await savingsService.WithdrawAsync(
                context.Id,
                period.Id,
                request.Amount,
                request.Currency ?? context.BaseCurrency,
                User.GetUserId(),
                ct);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        await goalService.RefreshCompletionFromSavingsAsync(context.Id, ct);
        return Ok();
    }

    [HttpDelete("savings/deposits/{depositId:guid}")]
    public async Task<IActionResult> DeleteSavingsDeposit(Guid depositId, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        try
        {
            await savingsService.DeleteDepositAsync(context.Id, depositId, User.GetUserId(), ct);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(new { message = ex.Message });
        }

        await goalService.RefreshCompletionFromSavingsAsync(context.Id, ct);
        return Ok();
    }

    [HttpPost("savings/plan")]
    public async Task<IActionResult> SetPlan([FromBody] SavingsPlanRequest request, CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        await savingsService.SetPlanAsync(
            context.Id,
            period.Id,
            request.PlannedAmount,
            request.Currency ?? context.BaseCurrency,
            User.GetUserId(),
            ct);
        return Ok();
    }

    [HttpPost("savings/goals")]
    public async Task<IActionResult> CreateGoal([FromBody] GoalRequest request, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        var goal = await goalService.CreateAsync(
            context.Id,
            User.GetUserId(),
            request.Name,
            request.TargetAmount,
            request.Currency ?? context.BaseCurrency,
            ct);
        return Ok(new { goal.Id });
    }

    [HttpPost("savings/goals/{goalId:guid}/contribute")]
    public async Task<IActionResult> ContributeGoal(Guid goalId, [FromBody] GoalContributeRequest request, CancellationToken ct)
    {
        var (context, _) = await GetActiveContextAsync(ct);
        await goalService.ContributeAsync(
            goalId,
            User.GetUserId(),
            request.Amount,
            request.Currency ?? context.BaseCurrency,
            ct);
        return Ok();
    }

    [HttpDelete("savings/goals/{goalId:guid}")]
    public async Task<IActionResult> DeleteGoal(Guid goalId, CancellationToken ct)
    {
        await goalService.DeleteAsync(goalId, User.GetUserId(), ct);
        return Ok();
    }

    [HttpGet("reconciliation")]
    public async Task<IActionResult> Reconciliation(CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        var view = await reconciliationService.GetAsync(context.Id, period.Id, User.GetUserId(), ct);
        return Ok(ToReconciliationResponse(view));
    }

    public record ReconciliationManualEntryRequest(Guid Id, string Name, decimal Amount, string Currency);

    public record ReconciliationManualRequest(
        List<ReconciliationManualEntryRequest>? AssetItems,
        List<ReconciliationManualEntryRequest>? ObligationItems);

    [HttpPut("reconciliation")]
    public async Task<IActionResult> SaveReconciliation([FromBody] ReconciliationManualRequest request, CancellationToken ct)
    {
        var (context, period) = await GetActiveContextAsync(ct);
        try
        {
            var manual = new Domain.Models.ReconciliationManualInput(
                MapManualEntries(request.AssetItems),
                MapManualEntries(request.ObligationItems));
            var view = await reconciliationService.SaveManualAsync(
                context.Id, period.Id, User.GetUserId(), manual, ct);
            return Ok(ToReconciliationResponse(view));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    private static List<Domain.Models.ReconciliationManualEntry> MapManualEntries(
        List<ReconciliationManualEntryRequest>? items) =>
        (items ?? [])
            .Where(x => x.Amount != 0 && !string.IsNullOrWhiteSpace(x.Name))
            .Select(x => new Domain.Models.ReconciliationManualEntry(
                x.Id == Guid.Empty ? Guid.NewGuid() : x.Id,
                x.Name.Trim(),
                x.Amount,
                x.Currency.ToUpperInvariant()))
            .ToList();

    private static object ToReconciliationResponse(Domain.Models.ReconciliationView view) => new
    {
        view.PeriodId,
        view.PeriodLabel,
        baseCurrency = view.BaseCurrency,
        view.CanEdit,
        assets = ToSide(view.Assets),
        obligations = ToSide(view.Obligations),
        summary = new
        {
            view.Summary.LedgerIncome,
            view.Summary.LedgerExpenses,
            view.Summary.LedgerTotal,
            view.Summary.AssetTotal,
            view.Summary.ObligationTotal,
            view.Summary.ActualTotal,
            view.Summary.Difference
        },
        manual = new
        {
            assetItems = view.Manual.AssetItems.Select(x => new
            {
                id = x.Id,
                name = x.Name,
                amount = x.Amount,
                currency = x.Currency
            }),
            obligationItems = view.Manual.ObligationItems.Select(x => new
            {
                id = x.Id,
                name = x.Name,
                amount = x.Amount,
                currency = x.Currency
            })
        }
    };

    private static object ToSide(Domain.Models.ReconciliationSide side) => new
    {
        lines = side.Lines.Select(l => new
        {
            l.Key,
            l.Label,
            l.IsManual,
            entryId = l.EntryId,
            amounts = l.Amounts.Select(a => new { currency = a.Currency, amount = a.Amount })
        }),
        totals = side.Totals.Select(a => new { currency = a.Currency, amount = a.Amount }),
        totalBase = side.TotalBase
    };
}
