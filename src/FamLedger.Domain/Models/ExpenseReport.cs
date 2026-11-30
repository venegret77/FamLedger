namespace FamLedger.Domain.Models;

public record ExpenseReport(
    DateOnly From,
    DateOnly To,
    string BaseCurrency,
    decimal TotalBaseAmount,
    decimal? TotalEurAmount,
    IReadOnlyList<ExpenseReportCategory> Categories);

public record ExpenseReportCategory(Guid? CategoryId, string Name, decimal BaseAmount, decimal? EurAmount);
