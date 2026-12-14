using FamLedger.Domain.Entities;
using FamLedger.Domain.Enums;
using FamLedger.Interfaces.Services;
using FamLedger.Repository;
using FamLedger.Services;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace FamLedger.Services.Tests;

public class TotalSpendingLimitServiceTests
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly long _telegramId = 777;
    private readonly BudgetContext _context = new() { Name = "Test", IsPersonal = false };
    private readonly BudgetPeriod _period;
    private readonly RacingDbContext _db;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly Mock<INotificationService> _notifications = new();
    private readonly TotalSpendingLimitService _sut;

    public TotalSpendingLimitServiceTests()
    {
        _period = new BudgetPeriod { ContextId = _context.Id };
        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        _db = new RacingDbContext(_options);
        _db.BudgetContexts.Add(_context);
        _db.Users.Add(new User { Id = _userId, TelegramUserId = _telegramId });
        _db.SaveChanges();

        var periods = new Mock<IBudgetPeriodService>();
        periods.Setup(p => p.EnsureActivePeriodAsync(It.IsAny<BudgetContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _period);
        _sut = new TotalSpendingLimitService(_db, periods.Object, _notifications.Object);
    }

    // personal = true gives an Audience.Self limit; false (family budget) gives Audience.Family.
    private Task<TotalSpendingLimit> SaveLimitAsync(
        decimal amount = 1000,
        Guid? userId = null,
        bool personal = true) =>
        _sut.UpsertAsync(_context.Id, userId ?? _userId, amount, null, true, personal);

    private sealed class RacingDbContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        public Func<Task>? BeforeSave { get; set; }

        public override async Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            var hook = BeforeSave;
            BeforeSave = null;
            if (hook is not null) await hook();
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
    }

    private async Task AddTxAsync(decimal baseAmount, TransactionKind kind = TransactionKind.Expense, Guid? categoryId = null)
    {
        _db.Transactions.Add(new Transaction
        {
            ContextId = _context.Id, PeriodId = _period.Id, CategoryId = categoryId,
            CreatedByUserId = _userId, Kind = kind, BaseAmount = baseAmount, Amount = baseAmount,
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task Upsert_Should_UseDefaultThresholds_And_UpdateExisting()
    {
        var created = await SaveLimitAsync();
        Assert.Equal([25, 50, 75, 95], created.ThresholdPercents);

        var updated = await _sut.UpsertAsync(
            _context.Id, _userId, 2000, [80, 40], false, true);

        Assert.Equal(created.Id, updated.Id);
        Assert.Equal(2000m, updated.LimitAmount);
        Assert.Equal([40, 80], updated.ThresholdPercents);
        Assert.False(updated.IsEnabled);
        Assert.Equal(1, await _db.TotalSpendingLimits.CountAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Upsert_Should_Throw_When_AmountNotPositive(decimal amount)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveLimitAsync(amount));
    }

    [Fact]
    public async Task Upsert_Should_ForceAudience_ByContextType()
    {
        var personal = await SaveLimitAsync(personal: true);
        Assert.Equal(ReminderAudience.Self, personal.Audience);

        var family = await SaveLimitAsync(personal: false);
        Assert.Equal(personal.Id, family.Id);
        Assert.Equal(ReminderAudience.Family, family.Audience);
    }

    [Fact]
    public async Task UpsertAndDelete_Should_Forbid_When_NotCreator()
    {
        await SaveLimitAsync(personal: false);
        var other = Guid.NewGuid();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SaveLimitAsync(userId: other));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.DeleteAsync(_context.Id, other));
        Assert.NotNull(await _sut.GetAsync(_context.Id, other));
    }

    [Fact]
    public async Task Get_Should_HideSelfLimit_FromOtherUsers()
    {
        await SaveLimitAsync();

        Assert.NotNull(await _sut.GetAsync(_context.Id, _userId));
        Assert.Null(await _sut.GetAsync(_context.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task Delete_Should_RemoveLimit_And_BeIdempotent()
    {
        await SaveLimitAsync();
        await _sut.DeleteAsync(_context.Id, _userId);
        await _sut.DeleteAsync(_context.Id, _userId);

        Assert.Null(await _sut.GetAsync(_context.Id, _userId));
    }

    [Fact]
    public async Task GetProgress_Should_CountExpensesWithoutCategory_And_IgnoreIncome()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(200);
        await AddTxAsync(100, categoryId: Guid.NewGuid());
        await AddTxAsync(5000, TransactionKind.Income);

        var progress = await _sut.GetProgressAsync(_context.Id, _userId);

        Assert.NotNull(progress);
        Assert.Equal(300m, progress.Spent);
        Assert.Equal(30, progress.PercentUsed);
    }

    [Fact]
    public async Task GetProgress_Should_ReturnNull_When_NoLimitOrDisabled()
    {
        Assert.Null(await _sut.GetProgressAsync(_context.Id, _userId));
        await _sut.UpsertAsync(_context.Id, _userId, 1000, null, false, true);
        Assert.Null(await _sut.GetProgressAsync(_context.Id, _userId));
    }

    [Fact]
    public async Task Evaluate_Should_Notify50_Once_When_Crossing25To50()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(300);
        var first = await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);
        Assert.Equal(25, first!.ThresholdPercent);

        await AddTxAsync(250);
        var second = await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);

        Assert.Equal(55, second!.PercentUsed);
        Assert.Equal(50, second.ThresholdPercent);
        Assert.Contains("Общий лимит: 55% (порог 50%)", second.Message);
        _notifications.Verify(n => n.SendTelegramAsync(_telegramId,
            It.Is<string>(m => m.Contains("(порог 25%)")), It.IsAny<CancellationToken>()), Times.Once);
        _notifications.Verify(n => n.SendTelegramAsync(_telegramId,
            It.Is<string>(m => m.Contains("Общий лимит: 55% (порог 50%)")), It.IsAny<CancellationToken>()), Times.Once);

        await AddTxAsync(10);
        await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);
        _notifications.Verify(n => n.SendTelegramAsync(
            It.IsAny<long>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Evaluate_Should_NotRenotify_OnLaterDay_WithinSamePeriod()
    {
        var limit = await SaveLimitAsync(1000);
        _db.TotalLimitThresholdFires.Add(new TotalLimitThresholdFire
        {
            LimitId = limit.Id, PeriodId = _period.Id, ThresholdPercent = 25,
            FiredAtUtc = DateTime.UtcNow.AddDays(-3),
        });
        await _db.SaveChangesAsync();
        await AddTxAsync(300);

        await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);

        _notifications.Verify(n => n.SendTelegramAsync(
            It.IsAny<long>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Evaluate_Should_Notify_Again_InNewPeriod()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(300);
        await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);

        _period.Id = Guid.NewGuid();
        await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);
        _notifications.Verify(n => n.SendTelegramAsync(
            It.IsAny<long>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        await AddTxAsync(300);
        await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);
        _notifications.Verify(n => n.SendTelegramAsync(
            It.IsAny<long>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Evaluate_Should_CountExpensesWithoutCategory_And_IgnoreIncome()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(600);
        await AddTxAsync(9000, TransactionKind.Income);

        var alert = await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, false);

        Assert.Equal(60, alert!.PercentUsed);
        Assert.Equal(50, alert.ThresholdPercent);
        Assert.False(alert.OverLimit);
        Assert.Empty(_db.TotalLimitThresholdFires);
        _notifications.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Evaluate_Should_ReportOverLimit_And_NotifyFamily()
    {
        await SaveLimitAsync(1000, personal: false);
        await AddTxAsync(1100);

        var alert = await _sut.EvaluateAfterExpenseAsync(_context.Id, Guid.NewGuid(), true);

        Assert.True(alert!.OverLimit);
        _notifications.Verify(n => n.NotifyContextMembersAsync(
            _context.Id, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Fact]
    public async Task Evaluate_Should_ReturnNull_When_BelowFirstThreshold_Disabled_Or_OtherUsersSelfLimit()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(100);
        Assert.Null(await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true));

        await AddTxAsync(500);
        Assert.Null(await _sut.EvaluateAfterExpenseAsync(_context.Id, Guid.NewGuid(), true));

        await _sut.UpsertAsync(_context.Id, _userId, 1000, null, false, true);
        Assert.Null(await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true));
    }

    [Fact]
    public async Task Evaluate_Should_ReturnAlert_OnlyWhen_ThresholdNewlyCrossed()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(300);
        Assert.NotNull(await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true));

        await AddTxAsync(10);
        Assert.Null(await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true));

        await AddTxAsync(200);
        var crossed = await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);
        Assert.Equal(50, crossed!.ThresholdPercent);
    }

    [Fact]
    public async Task Evaluate_Should_NotThrowOrSend_When_ParallelRequestAlreadyRecordedFire()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(300);
        // The in-memory provider reports duplicate keys as ArgumentException, Npgsql as DbUpdateException.
        _db.BeforeSave = () => throw new DbUpdateException("duplicate key value violates unique constraint");

        var alert = await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);

        Assert.Null(alert);
        _notifications.VerifyNoOtherCalls();
        Assert.DoesNotContain(_db.ChangeTracker.Entries<TotalLimitThresholdFire>(), e => e.State == EntityState.Added);
    }

    [Fact]
    public async Task Evaluate_Should_NotThrow_When_StaleFireDeletedConcurrently()
    {
        var limit = await SaveLimitAsync(1000);
        await AddTxAsync(300);
        _db.TotalLimitThresholdFires.Add(new TotalLimitThresholdFire
            { LimitId = limit.Id, PeriodId = _period.Id, ThresholdPercent = 50 });
        await _db.SaveChangesAsync();
        _db.BeforeSave = async () =>
        {
            await using var other = new RacingDbContext(_options);
            other.TotalLimitThresholdFires.RemoveRange(other.TotalLimitThresholdFires);
            await other.SaveChangesAsync();
        };

        var alert = await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);

        Assert.Equal(25, alert!.ThresholdPercent);
        _notifications.Verify(n => n.SendTelegramAsync(
            _telegramId, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Reconcile_Should_RemoveFires_AboveCurrentPercent_AllowingRenotify()
    {
        await SaveLimitAsync(1000);
        await AddTxAsync(300);
        await AddTxAsync(300);
        await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);
        Assert.Equal(2, await _db.TotalLimitThresholdFires.CountAsync());

        var big = await _db.Transactions.Where(t => t.BaseAmount == 300).FirstAsync();
        _db.Transactions.Remove(big);
        await _db.SaveChangesAsync();
        await _sut.ReconcileFiresAfterSpendChangeAsync(_context.Id);

        var left = await _db.TotalLimitThresholdFires.Select(f => f.ThresholdPercent).ToListAsync();
        Assert.Equal([25], left);

        await AddTxAsync(300);
        await _sut.EvaluateAfterExpenseAsync(_context.Id, _userId, true);
        _notifications.Verify(n => n.SendTelegramAsync(_telegramId,
            It.Is<string>(m => m.Contains("(порог 50%)")), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }
}
