using FamLedger.Api.Extensions;
using FamLedger.Domain.Entities;
using FamLedger.Domain.Models;
using FamLedger.Interfaces.Services;
using FamLedger.Repository;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FamLedger.Api.Controllers;

[ApiController]
[Route("api/total-limit")]
[Authorize]
public class TotalLimitController(
    AppDbContext db,
    IUserService userService,
    ITotalSpendingLimitService limitService) : ControllerBase
{
    public record TotalLimitRequest(
        decimal LimitAmount,
        int[]? ThresholdPercents,
        bool? IsEnabled);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        try
        {
            var (context, userId) = await GetActiveContextAsync(ct);
            var limit = await limitService.GetAsync(context.Id, userId, ct);
            if (limit is null) return NoContent();

            var progress = await limitService.GetProgressAsync(context.Id, userId, ct);
            return Ok(ToDto(limit, userId, progress));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPut]
    public async Task<IActionResult> Upsert([FromBody] TotalLimitRequest request, CancellationToken ct)
    {
        try
        {
            var (context, userId) = await GetActiveContextAsync(ct);
            var saved = await limitService.UpsertAsync(
                context.Id,
                userId,
                request.LimitAmount,
                request.ThresholdPercents,
                request.IsEnabled ?? true,
                context.IsPersonal,
                ct);
            var progress = await limitService.GetProgressAsync(context.Id, userId, ct);
            return Ok(ToDto(saved, userId, progress));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        try
        {
            var (context, userId) = await GetActiveContextAsync(ct);
            await limitService.DeleteAsync(context.Id, userId, ct);
            return NoContent();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private async Task<(BudgetContext Context, Guid UserId)> GetActiveContextAsync(CancellationToken ct)
    {
        var user = await userService.GetByIdAsync(User.GetUserId(), ct)
            ?? throw new InvalidOperationException("User not found");
        if (user.ActiveContextId is null) throw new InvalidOperationException("No active context");
        var context = await db.BudgetContexts.FirstOrDefaultAsync(
                c => c.Id == user.ActiveContextId && c.Members.Any(m => m.UserId == user.Id), ct)
            ?? throw new InvalidOperationException("Context not found");
        return (context, user.Id);
    }

    private static object ToDto(TotalSpendingLimit l, Guid currentUserId, TotalLimitProgress? progress) => new
    {
        l.Id,
        l.LimitAmount,
        ThresholdPercents = l.ThresholdPercents ?? [],
        Audience = l.Audience.ToString(),
        l.IsEnabled,
        l.CreatedByUserId,
        CreatedByName = l.CreatedByUser.DisplayName ?? l.CreatedByUser.FirstName ?? l.CreatedByUser.Username,
        CanEdit = l.CreatedByUserId == currentUserId,
        Spent = progress?.Spent,
        PercentUsed = progress?.PercentUsed,
        l.CreatedAtUtc,
        l.UpdatedAtUtc,
    };
}
