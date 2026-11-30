using FamLedger.Domain.Entities;
using FamLedger.Domain.Enums;
using FamLedger.Domain.Models;
using FamLedger.Domain.ValueObjects;
using FamLedger.Interfaces.Services;
using FamLedger.Repository;
using Microsoft.EntityFrameworkCore;

namespace FamLedger.Services;

public class ExpenseReportService(AppDbContext db) : IExpenseReportService
{
    public async Task<ExpenseReport> GetAsync(BudgetContext context, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var baseCurrency = context.BaseCurrency.ToUpperInvariant();
        var showEur = baseCurrency != CurrencyCode.Eur;
        var expenses = await db.Transactions.AsNoTracking()
            .Where(t => t.ContextId == context.Id && t.Kind == TransactionKind.Expense && t.Date >= from && t.Date <= to)
            .GroupBy(t => new
            {
                CategoryId = t.Category != null && t.Category.ContextId == t.ContextId ? t.CategoryId : null,
                Name = t.Category != null && t.Category.ContextId == t.ContextId ? t.Category.Name : null,
                t.Date,
                t.PeriodId,
                t.Currency
            })
            .OrderBy(group => group.Key.Date)
            .Select(group => new { group.Key, Amount = group.Sum(t => t.Amount) })
            .ToListAsync(ct);

        if (expenses.Count == 0)
            return new ExpenseReport(from, to, baseCurrency, 0m, showEur ? 0m : null, []);

        var currencies = expenses.Select(expense => expense.Key.Currency.ToUpperInvariant())
            .Append(baseCurrency).Append(CurrencyCode.Eur).Distinct().Where(code => code != CurrencyCode.Rsd).ToArray();
        var periodIds = expenses.Select(expense => expense.Key.PeriodId).Distinct().ToArray();
        var lastDate = expenses[^1].Key.Date;
        var storedRates = await ExchangeRateService.ValidStoredRates(db).AsNoTracking()
            .Where(rate => currencies.Contains(rate.Currency) && rate.Date <= lastDate)
            .OrderBy(rate => rate.Date)
            .ToListAsync(ct);
        var overrides = await ExchangeRateService.ValidOverrides(db, context.Id).AsNoTracking()
            .Where(rate => currencies.Contains(rate.Currency) && (rate.PeriodId == null || periodIds.Contains(rate.PeriodId.Value)))
            .OrderBy(rate => rate.Id)
            .ToListAsync(ct);
        var overrideRates = new Dictionary<(Guid? PeriodId, string Currency), decimal>();
        foreach (var rate in overrides)
            overrideRates.TryAdd((rate.PeriodId, rate.Currency), rate.RateToRsd);

        var latestRates = new Dictionary<string, decimal>();
        var totals = new Dictionary<(Guid? Id, string? Name), (decimal Base, decimal Eur)>();
        var nextRate = 0;
        foreach (var expense in expenses)
        {
            var key = expense.Key;
            while (nextRate < storedRates.Count && storedRates[nextRate].Date <= key.Date)
            {
                var rate = storedRates[nextRate++];
                latestRates[rate.Currency] = rate.RateToRsd;
            }

            var currency = key.Currency.ToUpperInvariant();
            var baseAmount = ConvertAmount(expense.Amount, currency, baseCurrency, key.PeriodId);
            var eurAmount = showEur ? ConvertAmount(expense.Amount, currency, CurrencyCode.Eur, key.PeriodId) : 0m;

            var category = (key.CategoryId, key.Name);
            var total = totals.GetValueOrDefault(category);
            totals[category] = (total.Base + baseAmount, total.Eur + eurAmount);
        }

        var categories = totals.Select(category => new ExpenseReportCategory(
                category.Key.Id, category.Key.Name ?? "Без категории", category.Value.Base, showEur ? category.Value.Eur : null))
            .OrderByDescending(category => category.BaseAmount)
            .ThenBy(category => category.Name)
            .ThenBy(category => category.CategoryId)
            .ToList();
        return new ExpenseReport(from, to, baseCurrency, categories.Sum(category => category.BaseAmount),
            showEur ? categories.Sum(category => category.EurAmount.GetValueOrDefault()) : null, categories);

        decimal ConvertAmount(decimal amount, string source, string target, Guid periodId) =>
            source == target ? amount : amount * FindRate(source, periodId) / FindRate(target, periodId);

        decimal FindRate(string currency, Guid periodId)
        {
            if (currency == CurrencyCode.Rsd)
                return 1m;
            if (overrideRates.TryGetValue((periodId, currency), out var rate) ||
                overrideRates.TryGetValue((null, currency), out rate) || latestRates.TryGetValue(currency, out rate))
                return rate;
            return ExchangeRateService.GetFallbackRate(currency);
        }
    }
}
