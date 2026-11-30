using FamLedger.Domain.Entities;
using FamLedger.Domain.Enums;
using FamLedger.Domain.Models;
using FamLedger.Repository;
using Microsoft.EntityFrameworkCore;

namespace FamLedger.Services.Tests;

public sealed class ExpenseReportServiceTests(PostgresAuditFixture fixture) : IClassFixture<PostgresAuditFixture>
{
    private static readonly DateOnly From = new(2026, 11, 14);
    private static readonly DateOnly To = new(2026, 11, 15);

    [PostgresFact]
    public async Task GetAsync_GroupsAcrossPeriodsAndConvertsByExpenseDate()
    {
        await using var db = fixture.Open();
        var budget = new BudgetContext { InviteCode = "report-test", BaseCurrency = "USD" };
        var otherBudget = new BudgetContext { InviteCode = "other-test" };
        var firstPeriod = new BudgetPeriod { Context = budget, StartDate = From.AddMonths(-1), EndDate = From, IsClosed = true };
        var nextPeriod = new BudgetPeriod { Context = budget, StartDate = To, EndDate = To.AddMonths(1) };
        var otherPeriod = new BudgetPeriod { Context = otherBudget };
        var user = new User { TelegramUserId = 321 };
        var food = new Category { Context = budget, Name = "Продукты" };
        var otherFood = new Category { Context = budget, Name = food.Name };
        var foreignCategory = new Category { Context = otherBudget, Name = "Чужая категория" };
        db.Transactions.AddRange(
            Expense(firstPeriod, From, "EUR", 20, food),
            Expense(firstPeriod, From, "USD", 40, food),
            Expense(nextPeriod, To, "RSD", 1500, food),
            Expense(nextPeriod, To, "EUR", 5, otherFood),
            Expense(nextPeriod, To, "USD", 15, foreignCategory),
            Expense(firstPeriod, From.AddDays(-1), "EUR", 100, food),
            Expense(nextPeriod, To.AddDays(1), "EUR", 100, food),
            Expense(otherPeriod, To, "EUR", 100, foreignCategory));
        var income = Expense(nextPeriod, To, "EUR", 100, null);
        income.Kind = TransactionKind.Income;
        db.Transactions.Add(income);
        db.ExchangeRates.AddRange(
            new ExchangeRate { Date = From.AddDays(-1), Currency = "EUR", RateToRsd = 100 },
            new ExchangeRate { Date = From.AddDays(-1), Currency = "USD", RateToRsd = 80 },
            new ExchangeRate { Date = From, Currency = "USD", RateToRsd = 0 },
            new ExchangeRate { Date = To, Currency = "EUR", RateToRsd = 150 },
            new ExchangeRate { Date = To.AddDays(1), Currency = "EUR", RateToRsd = 200 });
        db.RateOverrides.Add(new RateOverride { Context = budget, PeriodId = nextPeriod.Id, Currency = "USD", RateToRsd = 100 });
        await db.SaveChangesAsync();

        var report = await new ExpenseReportService(db).GetAsync(budget, From, To, CancellationToken.None);

        Assert.Equal((From, To, "USD"), (report.From, report.To, report.BaseCurrency));
        Assert.Equal(102.5m, report.TotalBaseAmount);
        Assert.Equal(77m, report.TotalEurAmount);
        Assert.Collection(report.Categories,
            row => Assert.Equal(new ExpenseReportCategory(food.Id, food.Name, 80m, 62m), row),
            row => Assert.Equal(new ExpenseReportCategory(null, "Без категории", 15m, 10m), row),
            row => Assert.Equal(new ExpenseReportCategory(otherFood.Id, otherFood.Name, 7.5m, 5m), row));

        Transaction Expense(BudgetPeriod period, DateOnly date, string currency, decimal amount, Category? category) => new()
        {
            Context = period.Context,
            Period = period,
            CreatedByUser = user,
            Category = category,
            Date = date,
            Currency = currency,
            Amount = amount,
            BaseAmount = 1m
        };
    }

    [Fact]
    public async Task GetAsync_ReturnsOnlyEurForEurBudgetAndAcceptsSingleDay()
    {
        await using var db = OpenInMemory();
        var budget = new BudgetContext { BaseCurrency = "EUR" };
        var periodId = Guid.NewGuid();
        db.Transactions.AddRange(
            new Transaction { ContextId = budget.Id, PeriodId = periodId, Date = From, Currency = "EUR", Amount = 10m },
            new Transaction { ContextId = budget.Id, PeriodId = periodId, Date = From, Currency = "RSD", Amount = 117.36m });
        await db.SaveChangesAsync();

        var report = await new ExpenseReportService(db).GetAsync(budget, From, From, CancellationToken.None);

        Assert.Equal("EUR", report.BaseCurrency);
        Assert.Equal(11m, report.TotalBaseAmount);
        Assert.Null(report.TotalEurAmount);
        Assert.Equal(new ExpenseReportCategory(null, "Без категории", 11m, null), Assert.Single(report.Categories));
    }

    [Fact]
    public async Task GetAsync_ReturnsEmptyReportWhenThereAreNoExpensesInRange()
    {
        await using var db = OpenInMemory();
        var budget = new BudgetContext { BaseCurrency = "RSD" };

        var report = await new ExpenseReportService(db).GetAsync(budget, From, To, CancellationToken.None);

        Assert.Empty(report.Categories);
        Assert.Equal(0m, report.TotalBaseAmount);
        Assert.Equal(0m, report.TotalEurAmount);
    }

    private static AppDbContext OpenInMemory() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
