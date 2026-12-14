using FamLedger.Common;
using FamLedger.Domain.Models;

namespace FamLedger.Services.Tests;

public class BudgetSummaryFormatterTests
{
    private static BudgetSummary Summary() => new()
    {
        PeriodLabel = "Декабрь",
        Remaining = 900,
        DailyBudgetAtStart = 100,
        AvailableToday = 50,
        SpentToday = 10,
        Spent = 500,
        DaysRemaining = 5,
    };

    [Fact]
    public void FormatStats_Should_NotChange_When_NoTotalLimit()
    {
        var expected = string.Join(Environment.NewLine,
            "📊 Семья",
            "Период: Декабрь",
            "Остаток: 900 RSD",
            "Дневной бюджет: 100 RSD",
            "Доступно сегодня: 50 RSD",
            "Потрачено сегодня: 10 RSD",
            "Факт периода: 500 RSD",
            "Дней осталось: 5");

        Assert.Equal(expected, BudgetSummaryFormatter.FormatStats(Summary(), "RSD", "Семья"));
        Assert.Equal(expected, BudgetSummaryFormatter.FormatStats(Summary(), "RSD", "Семья", null, null));
    }

    [Fact]
    public void FormatStats_Should_ShowTotalLimitBeforeCategoryLimits()
    {
        var text = BudgetSummaryFormatter.FormatStats(
            Summary(), "RSD", null,
            [new CategoryLimitProgress("Еда", 100, 200, 50)],
            new TotalLimitProgress(800, 1000, 80));

        var total = text.IndexOf("📌 Общий лимит: 🟡 800 RSD / 1" , StringComparison.Ordinal);
        Assert.True(total > 0, text);
        Assert.Contains("(80%)", text);
        Assert.True(total < text.IndexOf("📌 Лимиты категорий:", StringComparison.Ordinal), text);
    }

    [Fact]
    public void FormatStats_Should_AppendTotalLimit_When_NoCategoryLimits()
    {
        var text = BudgetSummaryFormatter.FormatStats(
            Summary(), "RSD", null, null, new TotalLimitProgress(1200, 1000, 120));

        Assert.Contains("⚠️ ", text.Split('\n')[^1]);
        Assert.Contains("(120%)", text);
    }
}
