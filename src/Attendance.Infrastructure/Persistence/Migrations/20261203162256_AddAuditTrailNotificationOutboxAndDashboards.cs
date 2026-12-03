using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Attendance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditTrailNotificationOutboxAndDashboards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OvertimeRecords_Date_Status",
                table: "OvertimeRecords");

            migrationBuilder.DropIndex(
                name: "IX_LeaveApplications_Status_FromDate",
                table: "LeaveApplications");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceDaily_Date_Status",
                table: "AttendanceDaily");

            migrationBuilder.AddColumn<int>(
                name: "EmailAttempts",
                table: "Notifications",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "EmailError",
                table: "Notifications",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailNextAttemptAtUtc",
                table: "Notifications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailSentAtUtc",
                table: "Notifications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "EmailStatus",
                table: "Notifications",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Type = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ProcessedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PunchLogs_PunchTimeLocal",
                table: "PunchLogs",
                column: "PunchTimeLocal")
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "PunchType" });

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRecords_Date_Status",
                table: "OvertimeRecords",
                columns: new[] { "AttendanceDate", "Status" })
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "ExceedsDailyCap", "ExceedsMonthlyCap", "CapOverriddenAtUtc", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_EmailQueue",
                table: "Notifications",
                column: "EmailNextAttemptAtUtc",
                filter: "[EmailStatus] = 2");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveApplications_Status_FromDate",
                table: "LeaveApplications",
                columns: new[] { "Status", "FromDate" })
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveApplicationDays_LeaveDate",
                table: "LeaveApplicationDays",
                column: "LeaveDate",
                filter: "[IsDeleted] = 0")
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "DayPortion", "LeaveApplicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_UserId_TimestampUtc",
                table: "AuditLogs",
                columns: new[] { "UserId", "TimestampUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceDaily_Date_Status",
                table: "AttendanceDaily",
                columns: new[] { "AttendanceDate", "Status" })
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "LateInMinutes", "HasAnomaly", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Queue",
                table: "OutboxMessages",
                columns: new[] { "NextAttemptAtUtc", "Id" },
                filter: "[Status] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutboxMessages");

            migrationBuilder.DropIndex(
                name: "IX_PunchLogs_PunchTimeLocal",
                table: "PunchLogs");

            migrationBuilder.DropIndex(
                name: "IX_OvertimeRecords_Date_Status",
                table: "OvertimeRecords");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_EmailQueue",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_LeaveApplications_Status_FromDate",
                table: "LeaveApplications");

            migrationBuilder.DropIndex(
                name: "IX_LeaveApplicationDays_LeaveDate",
                table: "LeaveApplicationDays");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_UserId_TimestampUtc",
                table: "AuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceDaily_Date_Status",
                table: "AttendanceDaily");

            migrationBuilder.DropColumn(
                name: "EmailAttempts",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "EmailError",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "EmailNextAttemptAtUtc",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "EmailSentAtUtc",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "EmailStatus",
                table: "Notifications");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeRecords_Date_Status",
                table: "OvertimeRecords",
                columns: new[] { "AttendanceDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveApplications_Status_FromDate",
                table: "LeaveApplications",
                columns: new[] { "Status", "FromDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceDaily_Date_Status",
                table: "AttendanceDaily",
                columns: new[] { "AttendanceDate", "Status" });
        }
    }
}
