using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamLedger.Repository.Migrations
{
    /// <inheritdoc />
    public partial class TotalSpendingLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "total_spending_limits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ContextId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LimitAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ThresholdPercents = table.Column<int[]>(type: "integer[]", nullable: false),
                    Audience = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_total_spending_limits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_total_spending_limits_budget_contexts_ContextId",
                        column: x => x.ContextId,
                        principalTable: "budget_contexts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_total_spending_limits_users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "total_limit_threshold_fires",
                columns: table => new
                {
                    LimitId = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    ThresholdPercent = table.Column<int>(type: "integer", nullable: false),
                    FiredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_total_limit_threshold_fires", x => new { x.LimitId, x.PeriodId, x.ThresholdPercent });
                    table.ForeignKey(
                        name: "FK_total_limit_threshold_fires_budget_periods_PeriodId",
                        column: x => x.PeriodId,
                        principalTable: "budget_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_total_limit_threshold_fires_total_spending_limits_LimitId",
                        column: x => x.LimitId,
                        principalTable: "total_spending_limits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_total_limit_threshold_fires_PeriodId",
                table: "total_limit_threshold_fires",
                column: "PeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_total_spending_limits_ContextId",
                table: "total_spending_limits",
                column: "ContextId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_total_spending_limits_CreatedByUserId",
                table: "total_spending_limits",
                column: "CreatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "total_limit_threshold_fires");

            migrationBuilder.DropTable(
                name: "total_spending_limits");
        }
    }
}
