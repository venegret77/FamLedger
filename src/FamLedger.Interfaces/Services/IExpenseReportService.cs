using FamLedger.Domain.Entities;
using FamLedger.Domain.Models;

namespace FamLedger.Interfaces.Services;

public interface IExpenseReportService
{
    Task<ExpenseReport> GetAsync(BudgetContext context, DateOnly from, DateOnly to, CancellationToken ct);
}
