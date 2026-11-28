using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Attendance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPunchCaptureAndRegularizations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AttendanceRegularizations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<long>(type: "bigint", nullable: false),
                    AttendanceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RequestedInLocal = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RequestedOutLocal = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    AttachmentPath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ApproverId = table.Column<long>(type: "bigint", nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ApproverComment = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    AppliedToAttendance = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceRegularizations", x => x.Id);
                    table.CheckConstraint("CK_AttendanceRegularizations_Decision", "CASE WHEN [Status] IN (2, 3) THEN 1 ELSE 0 END = CASE WHEN [ApproverId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL THEN 1 ELSE 0 END");
                    table.CheckConstraint("CK_AttendanceRegularizations_RequestedTimes", "[RequestedInLocal] IS NOT NULL OR [RequestedOutLocal] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_AttendanceRegularizations_Employees_ApproverId",
                        column: x => x.ApproverId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceRegularizations_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PunchLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<long>(type: "bigint", nullable: false),
                    PunchTimeUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PunchTimeLocal = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PunchType = table.Column<byte>(type: "tinyint", nullable: false),
                    Source = table.Column<byte>(type: "tinyint", nullable: false),
                    DeviceId = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Latitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    Longitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    IsWithinGeofence = table.Column<bool>(type: "bit", nullable: true),
                    IpAddress = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: false),
                    ExternalRef = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PunchLogs_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRegularizations_ApproverId",
                table: "AttendanceRegularizations",
                column: "ApproverId");

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRegularizations_Employee_Date",
                table: "AttendanceRegularizations",
                columns: new[] { "EmployeeId", "AttendanceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRegularizations_PublicId",
                table: "AttendanceRegularizations",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AttendanceRegularizations_Employee_Date_Pending",
                table: "AttendanceRegularizations",
                columns: new[] { "EmployeeId", "AttendanceDate" },
                unique: true,
                filter: "[Status] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PunchLogs_Employee_ExternalRef",
                table: "PunchLogs",
                columns: new[] { "EmployeeId", "ExternalRef" },
                unique: true,
                filter: "[ExternalRef] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PunchLogs_Employee_Time",
                table: "PunchLogs",
                columns: new[] { "EmployeeId", "PunchTimeLocal" });

            migrationBuilder.CreateIndex(
                name: "IX_PunchLogs_PublicId",
                table: "PunchLogs",
                column: "PublicId",
                unique: true);

            // Raw punches are immutable (FR-3.4, BR-10). INSTEAD OF means the UPDATE or DELETE is never
            // carried out, whoever sends it: the application, a migration, or someone with SSMS. Corrections
            // are regularizations layered over the punches. TRUNCATE and DROP TABLE fire no trigger; they
            // need ALTER permission on the table, which the application login must not have in production.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [TR_PunchLogs_Immutable] ON [PunchLogs]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51010, N'PunchLogs is append-only (FR-3.4, BR-10): a raw punch can never be updated or deleted. Correct it with a regularization instead.', 1;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER [TR_PunchLogs_Immutable];");

            migrationBuilder.DropTable(
                name: "AttendanceRegularizations");

            migrationBuilder.DropTable(
                name: "PunchLogs");
        }
    }
}
