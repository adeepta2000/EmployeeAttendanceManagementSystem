using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Attendance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOvertime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OvertimeAuthorizations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<long>(type: "bigint", nullable: false),
                    AuthorizationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AuthorizedMinutes = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    RequestedById = table.Column<long>(type: "bigint", nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    CancelledById = table.Column<long>(type: "bigint", nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OvertimeAuthorizations", x => x.Id);
                    table.CheckConstraint("CK_OvertimeAuthorizations_Cancelled", "CASE WHEN [Status] = 2 THEN 1 ELSE 0 END = CASE WHEN [CancelledById] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL THEN 1 ELSE 0 END");
                    table.CheckConstraint("CK_OvertimeAuthorizations_Minutes", "[AuthorizedMinutes] BETWEEN 1 AND 1440");
                    table.CheckConstraint("CK_OvertimeAuthorizations_NotSelf", "[RequestedById] <> [EmployeeId]");
                    table.ForeignKey(
                        name: "FK_OvertimeAuthorizations_Employees_CancelledById",
                        column: x => x.CancelledById,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimeAuthorizations_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimeAuthorizations_Employees_RequestedById",
                        column: x => x.RequestedById,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OvertimeRules",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DepartmentId = table.Column<long>(type: "bigint", nullable: true),
                    DayType = table.Column<byte>(type: "tinyint", nullable: false),
                    Multiplier = table.Column<decimal>(type: "decimal(4,2)", precision: 4, scale: 2, nullable: false),
                    MinimumMinutes = table.Column<int>(type: "int", nullable: false),
                    RoundingMinutes = table.Column<int>(type: "int", nullable: false),
                    RoundingMode = table.Column<byte>(type: "tinyint", nullable: false),
                    DailyCapMinutes = table.Column<int>(type: "int", nullable: true),
                    MonthlyCapMinutes = table.Column<int>(type: "int", nullable: true),
                    RequiresPreApproval = table.Column<bool>(type: "bit", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OvertimeRules", x => x.Id);
                    table.CheckConstraint("CK_OvertimeRules_Effective", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                    table.CheckConstraint("CK_OvertimeRules_Minutes", "[MinimumMinutes] >= 0 AND [RoundingMinutes] >= 0 AND ([DailyCapMinutes] IS NULL OR [DailyCapMinutes] > 0) AND ([MonthlyCapMinutes] IS NULL OR [MonthlyCapMinutes] > 0)");
                    table.CheckConstraint("CK_OvertimeRules_Multiplier", "[Multiplier] > 0");
                    table.ForeignKey(
                        name: "FK_OvertimeRules_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OvertimeRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<long>(type: "bigint", nullable: false),
                    AttendanceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AttendanceDailyId = table.Column<long>(type: "bigint", nullable: false),
                    DayType = table.Column<byte>(type: "tinyint", nullable: false),
                    PunchedOtMinutes = table.Column<int>(type: "int", nullable: false),
                    AuthorizedMinutes = table.Column<int>(type: "int", nullable: true),
                    RawOtMinutes = table.Column<int>(type: "int", nullable: false),
                    ApprovedOtMinutes = table.Column<int>(type: "int", nullable: true),
                    AppliedMultiplier = table.Column<decimal>(type: "decimal(4,2)", precision: 4, scale: 2, nullable: false),
                    EquivalentMinutes = table.Column<int>(type: "int", nullable: false),
                    OvertimeRuleId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ApproverId = table.Column<long>(type: "bigint", nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ApproverComment = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ExceedsDailyCap = table.Column<bool>(type: "bit", nullable: false),
                    ExceedsMonthlyCap = table.Column<bool>(type: "bit", nullable: false),
                    CapOverriddenById = table.Column<long>(type: "bigint", nullable: true),
                    CapOverriddenAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    OverrideReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OvertimeRecords", x => x.Id);
                    table.CheckConstraint("CK_OvertimeRecords_Decision", "CASE WHEN [Status] IN (2, 3) THEN 1 ELSE 0 END = CASE WHEN [ApproverId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL THEN 1 ELSE 0 END");
                    table.CheckConstraint("CK_OvertimeRecords_Minutes", "[RawOtMinutes] > 0 AND [PunchedOtMinutes] >= [RawOtMinutes] AND [EquivalentMinutes] >= 0 AND ([AuthorizedMinutes] IS NULL OR [AuthorizedMinutes] >= 0) AND ([ApprovedOtMinutes] IS NULL OR [ApprovedOtMinutes] >= 0)");
                    table.CheckConstraint("CK_OvertimeRecords_Multiplier", "[AppliedMultiplier] > 0");
                    table.CheckConstraint("CK_OvertimeRecords_Override", "([CapOverriddenAtUtc] IS NULL AND [CapOverriddenById] IS NULL AND [OverrideReason] IS NULL) OR ([CapOverriddenAtUtc] IS NOT NULL AND [CapOverriddenById] IS NOT NULL AND [OverrideReason] IS NOT NULL AND ([ExceedsDailyCap] = 1 OR [ExceedsMonthlyCap] = 1))");
                    table.ForeignKey(
                        name: "FK_OvertimeRecords_AttendanceDaily_AttendanceDailyId",
                        column: x => x.AttendanceDailyId,
                        principalTable: "AttendanceDaily",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimeRecords_Employees_ApproverId",
                        column: x => x.ApproverId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimeRecords_Employees_CapOverriddenById",
                        column: x => x.CapOverriddenById,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimeRecords_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimeRecords_OvertimeRules_OvertimeRuleId",
                        column: x => x.OvertimeRuleId,
                        principalTable: "OvertimeRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeAuthorizations_CancelledById",
                table: "OvertimeAuthorizations",
                column: "CancelledById");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeAuthorizations_Employee_Date",
                table: "OvertimeAuthorizations",
                columns: new[] { "EmployeeId", "AuthorizationDate" });

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeAuthorizations_PublicId",
                table: "OvertimeAuthorizations",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeAuthorizations_RequestedById",
                table: "OvertimeAuthorizations",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "UX_OvertimeAuthorizations_Employee_Date_Authorized",
                table: "OvertimeAuthorizations",
                columns: new[] { "EmployeeId", "AuthorizationDate" },
                unique: true,
                filter: "[Status] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRecords_ApproverId",
                table: "OvertimeRecords",
                column: "ApproverId");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRecords_CapOverriddenById",
                table: "OvertimeRecords",
                column: "CapOverriddenById");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRecords_Date_Status",
                table: "OvertimeRecords",
                columns: new[] { "AttendanceDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRecords_OvertimeRuleId",
                table: "OvertimeRecords",
                column: "OvertimeRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRecords_PublicId",
                table: "OvertimeRecords",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_OvertimeRecords_AttendanceDaily",
                table: "OvertimeRecords",
                column: "AttendanceDailyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_OvertimeRecords_Employee_Date",
                table: "OvertimeRecords",
                columns: new[] { "EmployeeId", "AttendanceDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRules_Department_DayType_From",
                table: "OvertimeRules",
                columns: new[] { "DepartmentId", "DayType", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRules_PublicId",
                table: "OvertimeRules",
                column: "PublicId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OvertimeAuthorizations");

            migrationBuilder.DropTable(
                name: "OvertimeRecords");

            migrationBuilder.DropTable(
                name: "OvertimeRules");
        }
    }
}
