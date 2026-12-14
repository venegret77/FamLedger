using System.Text;
using FamLedger.Domain.Models;

namespace FamLedger.Common;

public static class BudgetSummaryFormatter
{
    public static string FormatStats(
        BudgetSummary summary,
        string currency,
        string? contextName = null,
        IReadOnlyList<CategoryLimitProgress>? categoryLimits = null,
        TotalLimitProgress? totalLimit = null)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(contextName))
            sb.AppendLine($"📊 {contextName}");
        if (!string.IsNullOrWhiteSpace(summary.PeriodLabel))
            sb.AppendLine($"Период: {summary.PeriodLabel}");
        sb.AppendLine($"Остаток: {MoneyFormatter.Format(summary.Remaining, currency)}");
        sb.AppendLine($"Дневной бюджет: {MoneyFormatter.Format(summary.DailyBudgetAtStart, currency)}");
        sb.AppendLine($"Доступно сегодня: {MoneyFormatter.Format(summary.AvailableToday, currency)}");
        sb.AppendLine($"Потрачено сегодня: {MoneyFormatter.Format(summary.SpentToday, currency)}");
        sb.AppendLine($"Факт периода: {MoneyFormatter.Format(summary.Spent, currency)}");
        if (summary.TopUps > 0)
            sb.AppendLine($"Пополнения: {MoneyFormatter.Format(summary.TopUps, currency)}");
        sb.Append($"Дней осталось: {summary.DaysRemaining}");

        AppendTotalLimit(sb, currency, totalLimit);
        AppendCategoryLimits(sb, currency, categoryLimits);
        return sb.ToString();
    }

    public static void AppendTotalLimit(StringBuilder sb, string currency, TotalLimitProgress? totalLimit)
    {
        if (totalLimit is null)
            return;

        sb.AppendLine();
        sb.AppendLine();
        var spent = MoneyFormatter.Format(totalLimit.Spent, currency);
        var cap = MoneyFormatter.Format(totalLimit.LimitAmount, currency);
        var mark = totalLimit.PercentUsed >= 100 ? "⚠️ " : totalLimit.PercentUsed >= 75 ? "🟡 " : "• ";
        sb.Append($"📌 Общий лимит: {mark}{spent} / {cap} ({totalLimit.PercentUsed}%)");
    }

    public static void AppendCategoryLimits(
        StringBuilder sb,
        string currency,
        IReadOnlyList<CategoryLimitProgress>? categoryLimits)
    {
        if (categoryLimits is null || categoryLimits.Count == 0)
            return;

        sb.AppendLine();
        sb.AppendLine();
        sb.Append("📌 Лимиты категорий:");
        foreach (var limit in categoryLimits)
        {
            sb.AppendLine();
            var spent = MoneyFormatter.Format(limit.Spent, currency);
            var cap = MoneyFormatter.Format(limit.LimitAmount, currency);
            var mark = limit.PercentUsed >= 100 ? "⚠️ " : limit.PercentUsed >= 75 ? "🟡 " : "• ";
            sb.Append($"{mark}{limit.CategoryName}: {spent} / {cap} ({limit.PercentUsed}%)");
        }
    }

    public static string FormatBudgetAlert(BudgetSummary summary, string currency, int percentUsed, int threshold)
    {
        var daily = MoneyFormatter.Format(summary.DailyBudgetAtStart, currency);
        var available = MoneyFormatter.Format(summary.AvailableToday, currency);

        if (summary.AvailableToday < 0 || percentUsed >= 100)
        {
            return $"⚠️ Вы вышли за рамки дневного бюджета.\n" +
                   $"Дневной бюджет: {daily}\n" +
                   $"Доступно сегодня: {available}";
        }

        return $"⚠️ Использовано уже {percentUsed}% дневного бюджета (порог {threshold}%).\n" +
               $"Дневной бюджет: {daily}\n" +
               $"Доступно сегодня: {available}";
    }

    /// <summary>
    /// Доля дневного бюджета, уже «съеденная» относительно «Доступно сегодня».
    /// 0% — доступно ≥ дневного; 80% — осталось 20% дневного; &gt;100% — ушли в минус.
    /// </summary>
    public static int? TryGetDailySpendPercent(BudgetSummary summary)
    {
        var daily = summary.DailyBudgetAtStart;
        if (daily <= 0)
            return summary.AvailableToday < 0 ? 100 : null;

        var used = daily - summary.AvailableToday;
        if (used <= 0) return 0;
        return (int)Math.Round(used / daily * 100m, MidpointRounding.AwayFromZero);
    }

    public static bool IsDailyBudgetAlertTriggered(
        BudgetSummary summary,
        int thresholdPercent,
        out int percentUsed)
    {
        percentUsed = 0;
        if (summary.AvailableToday < 0)
        {
            percentUsed = TryGetDailySpendPercent(summary) ?? 100;
            return true;
        }

        var percent = TryGetDailySpendPercent(summary);
        if (percent is null) return false;
        percentUsed = percent.Value;
        return percentUsed >= thresholdPercent;
    }
}
