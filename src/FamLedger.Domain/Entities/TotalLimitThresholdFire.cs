namespace FamLedger.Domain.Entities;

public class TotalLimitThresholdFire
{
    public Guid LimitId { get; set; }
    public Guid PeriodId { get; set; }
    public int ThresholdPercent { get; set; }
    public DateTime FiredAtUtc { get; set; } = DateTime.UtcNow;

    public TotalSpendingLimit Limit { get; set; } = null!;
    public BudgetPeriod Period { get; set; } = null!;
}
