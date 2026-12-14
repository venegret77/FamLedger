using FamLedger.Common;
using FamLedger.Domain.Entities;
using FamLedger.Domain.Enums;
using FamLedger.Domain.Models;
using FamLedger.Interfaces.Services;
using FamLedger.Repository;
using Microsoft.EntityFrameworkCore;

namespace FamLedger.Services;

public class TotalSpendingLimitService(
    AppDbContext db,
    IBudgetPeriodService periodService,
    INotificationService notifications) : ITotalSpendingLimitService
{
    public async Task<TotalSpendingLimit?> GetAsync(
        Guid contextId,
        Guid userId,
        CancellationToken ct = default)
    {
        return await db.TotalSpendingLimits
            .AsNoTracking()
            .Include(l => l.CreatedByUser)
            .FirstOrDefaultAsync(l =>
                l.ContextId == contextId &&
                (l.Audience == ReminderAudience.Family || l.CreatedByUserId == userId), ct);
    }

    public async Task<TotalSpendingLimit> UpsertAsync(
        Guid contextId,
        Guid userId,
        decimal limitAmount,
        IReadOnlyList<int>? thresholdPercents,
        bool isEnabled,
        bool isPersonalContext,
        CancellationToken ct = default)
    {
        if (limitAmount <= 0)
            throw new InvalidOperationException("Сумма лимита должна быть больше нуля");

        var thresholds = ThresholdPercentHelper.Normalize(
            thresholdPercents, ThresholdPercentHelper.DefaultTotalLimit);
        var limit = await db.TotalSpendingLimits.FirstOrDefaultAsync(l => l.ContextId == contextId, ct);
        if (limit is null)
        {
            limit = new TotalSpendingLimit
            {
                ContextId = contextId,
                CreatedByUserId = userId,
                CreatedAtUtc = DateTime.UtcNow,
            };
            db.TotalSpendingLimits.Add(limit);
        }
        else if (limit.CreatedByUserId != userId)
        {
            throw new UnauthorizedAccessException("Only the creator can edit this limit");
        }

        limit.LimitAmount = decimal.Round(limitAmount, 2);
        limit.ThresholdPercents = thresholds;
        // Семейный бюджет: лимит общий для всех; личный: только для автора.
        limit.Audience = isPersonalContext ? ReminderAudience.Self : ReminderAudience.Family;
        limit.IsEnabled = isEnabled;
        limit.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        return await db.TotalSpendingLimits
            .Include(l => l.CreatedByUser)
            .FirstAsync(l => l.Id == limit.Id, ct);
    }

    public async Task DeleteAsync(Guid contextId, Guid userId, CancellationToken ct = default)
    {
        var limit = await db.TotalSpendingLimits.FirstOrDefaultAsync(l => l.ContextId == contextId, ct);
        if (limit is null) return;
        if (limit.CreatedByUserId != userId)
            throw new UnauthorizedAccessException("Only the creator can delete this limit");

        db.TotalSpendingLimits.Remove(limit);
        await db.SaveChangesAsync(ct);
    }

    public async Task<TotalLimitProgress?> GetProgressAsync(
        Guid contextId,
        Guid userId,
        CancellationToken ct = default)
    {
        var context = await db.BudgetContexts.FindAsync([contextId], ct);
        if (context is null) return null;

        var limit = await db.TotalSpendingLimits
            .AsNoTracking()
            .FirstOrDefaultAsync(l =>
                l.ContextId == contextId &&
                l.IsEnabled &&
                (l.Audience == ReminderAudience.Family || l.CreatedByUserId == userId), ct);
        if (limit is null) return null;

        var period = await periodService.EnsureActivePeriodAsync(context, ct);
        var spent = await SumPeriodExpensesAsync(period.Id, ct);
        return new TotalLimitProgress(
            spent, limit.LimitAmount, ThresholdPercentHelper.PercentUsed(spent, limit.LimitAmount));
    }

    public async Task<TotalLimitAlertInfo?> EvaluateAfterExpenseAsync(
        Guid contextId,
        Guid actingUserId,
        bool notifyViaTelegram,
        CancellationToken ct = default)
    {
        var context = await db.BudgetContexts.FindAsync([contextId], ct);
        if (context is null) return null;

        var limit = await db.TotalSpendingLimits
            .Include(l => l.CreatedByUser)
            .FirstOrDefaultAsync(l => l.ContextId == contextId && l.IsEnabled, ct);
        if (limit is null || limit.LimitAmount <= 0) return null;

        var appliesToActor = limit.Audience == ReminderAudience.Family
            || limit.CreatedByUserId == actingUserId;
        if (!appliesToActor) return null;

        var period = await periodService.EnsureActivePeriodAsync(context, ct);
        var spent = await SumPeriodExpensesAsync(period.Id, ct);
        var percentUsed = ThresholdPercentHelper.PercentUsed(spent, limit.LimitAmount);
        var thresholds = ThresholdPercentHelper.Normalize(
            limit.ThresholdPercents, ThresholdPercentHelper.DefaultTotalLimit);

        await ClearUncrossedFiresAsync(limit.Id, period.Id, percentUsed, ct);

        if (!thresholds.Any(t => percentUsed >= t)) return null;

        var firedSet = (await db.TotalLimitThresholdFires
                .AsNoTracking()
                .Where(f => f.LimitId == limit.Id && f.PeriodId == period.Id)
                .Select(f => f.ThresholdPercent)
                .ToListAsync(ct))
            .ToHashSet();
        var newlyCrossed = ThresholdPercentHelper.GetNewlyCrossed(thresholds, percentUsed, firedSet);
        if (newlyCrossed.Count == 0) return null;

        var highest = newlyCrossed[^1];
        var alert = new TotalLimitAlertInfo(
            FormatAlert(spent, limit.LimitAmount, context.BaseCurrency, percentUsed, highest),
            percentUsed, highest, percentUsed >= 100);
        if (!notifyViaTelegram) return alert;

        // Сначала фиксируем пороги: при гонке PK не даст отправить дубль.
        foreach (var threshold in newlyCrossed)
        {
            db.TotalLimitThresholdFires.Add(new TotalLimitThresholdFire
            {
                LimitId = limit.Id,
                PeriodId = period.Id,
                ThresholdPercent = threshold,
                FiredAtUtc = DateTime.UtcNow,
            });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Параллельный запрос уже зафиксировал порог (PK) и сам отправит уведомление.
            DetachPendingFires();
            return null;
        }

        foreach (var threshold in newlyCrossed)
        {
            var message = FormatAlert(spent, limit.LimitAmount, context.BaseCurrency, percentUsed, threshold);
            if (limit.Audience == ReminderAudience.Family)
                await notifications.NotifyContextMembersAsync(limit.ContextId, message, ct);
            else if (limit.CreatedByUser is not null)
                await notifications.SendTelegramAsync(limit.CreatedByUser.TelegramUserId, message, ct);
        }

        return alert;
    }

    public async Task ReconcileFiresAfterSpendChangeAsync(Guid contextId, CancellationToken ct = default)
    {
        var context = await db.BudgetContexts.FindAsync([contextId], ct);
        if (context is null) return;

        var limit = await db.TotalSpendingLimits.FirstOrDefaultAsync(l => l.ContextId == contextId, ct);
        if (limit is null) return;

        var period = await periodService.EnsureActivePeriodAsync(context, ct);
        var spent = await SumPeriodExpensesAsync(period.Id, ct);
        await ClearUncrossedFiresAsync(
            limit.Id, period.Id, ThresholdPercentHelper.PercentUsed(spent, limit.LimitAmount), ct);
    }

    private async Task<decimal> SumPeriodExpensesAsync(Guid periodId, CancellationToken ct) =>
        await db.Transactions
            .AsNoTracking()
            .Where(t => t.PeriodId == periodId && t.Kind == TransactionKind.Expense)
            .SumAsync(t => (decimal?)t.BaseAmount, ct) ?? 0m;

    private async Task ClearUncrossedFiresAsync(
        Guid limitId,
        Guid periodId,
        int percentUsed,
        CancellationToken ct)
    {
        var stale = await db.TotalLimitThresholdFires
            .Where(f =>
                f.LimitId == limitId &&
                f.PeriodId == periodId &&
                f.ThresholdPercent > percentUsed)
            .ToListAsync(ct);
        if (stale.Count == 0) return;

        db.TotalLimitThresholdFires.RemoveRange(stale);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Строки уже удалены параллельным запросом: сбрасываем отслеживание.
            foreach (var fire in stale)
                db.Entry(fire).State = EntityState.Detached;
        }
    }

    private void DetachPendingFires()
    {
        foreach (var entry in db.ChangeTracker.Entries<TotalLimitThresholdFire>()
                     .Where(e => e.State == EntityState.Added)
                     .ToList())
            entry.State = EntityState.Detached;
    }

    private static string FormatAlert(
        decimal spent,
        decimal limitAmount,
        string currency,
        int percentUsed,
        int threshold) =>
        $"⚠️ Общий лимит: {percentUsed}% (порог {threshold}%). " +
        $"Потрачено {MoneyFormatter.Format(spent, currency)} из {MoneyFormatter.Format(limitAmount, currency)}";
}
