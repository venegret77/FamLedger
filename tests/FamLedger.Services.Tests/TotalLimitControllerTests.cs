using System.Security.Claims;
using FamLedger.Api.Controllers;
using FamLedger.Domain.Entities;
using FamLedger.Domain.Enums;
using FamLedger.Interfaces.Services;
using FamLedger.Repository;
using FamLedger.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace FamLedger.Services.Tests;

public class TotalLimitControllerTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IUserService> _users = new();
    private readonly BudgetContext _family = new() { Name = "Family", IsPersonal = false };
    private readonly User _head = new() { Id = Guid.NewGuid(), TelegramUserId = 1, FirstName = "Head" };
    private readonly User _member = new() { Id = Guid.NewGuid(), TelegramUserId = 2, FirstName = "Member" };
    private readonly User _outsider = new() { Id = Guid.NewGuid(), TelegramUserId = 3, FirstName = "Outsider" };
    private readonly ITotalSpendingLimitService _service;

    public TotalLimitControllerTests()
    {
        _db.BudgetContexts.Add(_family);
        _db.Users.AddRange(_head, _member, _outsider);
        _db.ContextMembers.AddRange(
            new ContextMember { ContextId = _family.Id, UserId = _head.Id },
            new ContextMember { ContextId = _family.Id, UserId = _member.Id });
        _db.SaveChanges();

        _head.ActiveContextId = _family.Id;
        _member.ActiveContextId = _family.Id;
        _outsider.ActiveContextId = _family.Id;
        _users.Setup(u => u.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                new[] { _head, _member, _outsider }.FirstOrDefault(u => u.Id == id));

        var periods = new Mock<IBudgetPeriodService>();
        periods.Setup(p => p.EnsureActivePeriodAsync(It.IsAny<BudgetContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BudgetPeriod { ContextId = _family.Id });
        _service = new TotalSpendingLimitService(_db, periods.Object, Mock.Of<INotificationService>());
    }

    private TotalLimitController ControllerFor(User user)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "test"));
        return new TotalLimitController(_db, _users.Object, _service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } },
        };
    }

    private static T Prop<T>(object? dto, string name) =>
        (T)dto!.GetType().GetProperty(name)!.GetValue(dto)!;

    [Fact]
    public async Task Get_Should_ReturnNoContent_When_NoLimit()
    {
        Assert.IsType<NoContentResult>(await ControllerFor(_head).Get(default));
    }

    [Fact]
    public async Task Get_Should_ReturnBadRequest_When_NoActiveContext()
    {
        _head.ActiveContextId = null;

        Assert.IsType<BadRequestObjectResult>(await ControllerFor(_head).Get(default));
    }

    [Fact]
    public async Task Get_And_Put_Should_ReturnBadRequest_When_UserIsNotMemberOfActiveContext()
    {
        var controller = ControllerFor(_outsider);

        Assert.IsType<BadRequestObjectResult>(await controller.Get(default));
        Assert.IsType<BadRequestObjectResult>(
            await controller.Upsert(new TotalLimitController.TotalLimitRequest(1000, null, true), default));
        Assert.IsType<BadRequestObjectResult>(await controller.Delete(default));
    }

    [Fact]
    public async Task Put_Should_ForceFamilyAudience_And_ShowLimitReadOnlyToOtherMembers()
    {
        var saved = await ControllerFor(_head).Upsert(
            new TotalLimitController.TotalLimitRequest(1000, null, true), default);

        var dto = Assert.IsType<OkObjectResult>(saved).Value;
        Assert.Equal("Family", Prop<string>(dto, "Audience"));
        Assert.True(Prop<bool>(dto, "CanEdit"));

        var asMember = Assert.IsType<OkObjectResult>(await ControllerFor(_member).Get(default)).Value;
        Assert.Equal(1000m, Prop<decimal>(asMember, "LimitAmount"));
        Assert.False(Prop<bool>(asMember, "CanEdit"));
    }

    [Fact]
    public async Task Put_And_Delete_Should_ReturnForbid_When_NotCreator()
    {
        await ControllerFor(_head).Upsert(new TotalLimitController.TotalLimitRequest(1000, null, true), default);
        var controller = ControllerFor(_member);

        Assert.IsType<ForbidResult>(
            await controller.Upsert(new TotalLimitController.TotalLimitRequest(5, null, true), default));
        Assert.IsType<ForbidResult>(await controller.Delete(default));
    }

    [Fact]
    public async Task Put_Should_ForceSelfAudience_InPersonalBudget()
    {
        var personal = new BudgetContext { Name = "Mine", IsPersonal = true };
        _db.BudgetContexts.Add(personal);
        _db.ContextMembers.Add(new ContextMember { ContextId = personal.Id, UserId = _head.Id });
        await _db.SaveChangesAsync();
        _head.ActiveContextId = personal.Id;

        var result = await ControllerFor(_head).Upsert(
            new TotalLimitController.TotalLimitRequest(1000, null, true), default);

        Assert.Equal("Self", Prop<string>(Assert.IsType<OkObjectResult>(result).Value, "Audience"));
    }
}
