using FamLedger.Common;

namespace FamLedger.Services.Tests;

public class ThresholdPercentHelperTests
{
    [Fact]
    public void Normalize_Should_SortUniqueAndFallback()
    {
        Assert.Equal([25, 50, 75, 95], ThresholdPercentHelper.DefaultCategoryLimit);
        Assert.Equal([50, 80], ThresholdPercentHelper.Normalize([80, 50, 50, 0, 101], [80]));
        Assert.Equal([80], ThresholdPercentHelper.Normalize(null, ThresholdPercentHelper.DefaultBudgetAlert));
    }

    [Fact]
    public void GetNewlyCrossed_Should_SkipAlreadyFired()
    {
        var newly = ThresholdPercentHelper.GetNewlyCrossed(
            [50, 80, 90],
            percentUsed: 85,
            alreadyFiredToday: new HashSet<int> { 50 });

        Assert.Equal([80], newly);
    }

    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(50, 100, 50)]
    [InlineData(1, 200, 1)]
    [InlineData(1, 3, 33)]
    [InlineData(2, 3, 67)]
    [InlineData(150, 100, 150)]
    [InlineData(10, 0, 0)]
    [InlineData(10, -5, 0)]
    public void PercentUsed_Should_RoundAwayFromZeroAndGuardZeroLimit(decimal spent, decimal limit, int expected)
    {
        Assert.Equal(expected, ThresholdPercentHelper.PercentUsed(spent, limit));
    }
}
