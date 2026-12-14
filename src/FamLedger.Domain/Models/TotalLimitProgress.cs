namespace FamLedger.Domain.Models;

public record TotalLimitProgress(
    decimal Spent,
    decimal LimitAmount,
    int PercentUsed);
