using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vyron.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApplicationRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Pattern = table.Column<string>(type: "TEXT", maxLength: 520, nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InstalledModels",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Version = table.Column<string>(type: "TEXT", nullable: false),
                    FilePath = table.Column<string>(type: "TEXT", nullable: false),
                    Sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    InstalledAt = table.Column<long>(type: "INTEGER", nullable: false),
                    LastVerifiedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    FileLastWriteUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    State = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    HealthCheckPassed = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastError = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstalledModels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OptimizationReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    CompletedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Origin = table.Column<string>(type: "TEXT", nullable: false),
                    BeforeJson = table.Column<string>(type: "TEXT", nullable: true),
                    AfterJson = table.Column<string>(type: "TEXT", nullable: true),
                    WarningsJson = table.Column<string>(type: "TEXT", nullable: false),
                    MemoryHeldBytes = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OptimizationReports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PerformanceSnapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Timestamp = table.Column<long>(type: "INTEGER", nullable: false),
                    CpuPercent = table.Column<double>(type: "REAL", nullable: false),
                    MemoryTotalBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    MemoryAvailableBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    SystemCacheBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    DiskActivePercent = table.Column<double>(type: "REAL", nullable: true),
                    DiskReadBytesPerSec = table.Column<double>(type: "REAL", nullable: true),
                    DiskWriteBytesPerSec = table.Column<double>(type: "REAL", nullable: true),
                    ProcessCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PerformanceSnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ScanRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Timestamp = table.Column<long>(type: "INTEGER", nullable: false),
                    ProcessCount = table.Column<int>(type: "INTEGER", nullable: false),
                    BackgroundProcessCount = table.Column<int>(type: "INTEGER", nullable: false),
                    SafeToReviewCount = table.Column<int>(type: "INTEGER", nullable: false),
                    RequiresAttentionCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ProtectedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    CpuPercent = table.Column<double>(type: "REAL", nullable: false),
                    MemoryUsedBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    MemoryTotalBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    AiUsed = table.Column<bool>(type: "INTEGER", nullable: false),
                    AiModelId = table.Column<string>(type: "TEXT", nullable: true),
                    DurationSeconds = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScanRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Json = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settings", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "StartupChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EntryId = table.Column<string>(type: "TEXT", nullable: false),
                    EntryName = table.Column<string>(type: "TEXT", nullable: false),
                    LocationDisplay = table.Column<string>(type: "TEXT", nullable: false),
                    Scope = table.Column<string>(type: "TEXT", nullable: false),
                    ApprovedSubKey = table.Column<string>(type: "TEXT", nullable: false),
                    ValueName = table.Column<string>(type: "TEXT", nullable: false),
                    Disabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    PreviousValue = table.Column<byte[]>(type: "BLOB", nullable: true),
                    NewValue = table.Column<byte[]>(type: "BLOB", nullable: true),
                    Timestamp = table.Column<long>(type: "INTEGER", nullable: false),
                    Restored = table.Column<bool>(type: "INTEGER", nullable: false),
                    RestoredAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StartupChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ActionRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReportId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Type = table.Column<string>(type: "TEXT", nullable: false),
                    TargetName = table.Column<string>(type: "TEXT", nullable: false),
                    TargetPath = table.Column<string>(type: "TEXT", nullable: true),
                    ProcessId = table.Column<int>(type: "INTEGER", nullable: true),
                    Origin = table.Column<string>(type: "TEXT", nullable: false),
                    Outcome = table.Column<string>(type: "TEXT", nullable: false),
                    Message = table.Column<string>(type: "TEXT", nullable: false),
                    IsReversible = table.Column<bool>(type: "INTEGER", nullable: false),
                    ReversalNote = table.Column<string>(type: "TEXT", nullable: true),
                    MemoryAtActionBytes = table.Column<long>(type: "INTEGER", nullable: true),
                    Timestamp = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActionRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ActionRecords_OptimizationReports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "OptimizationReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActionRecords_ReportId",
                table: "ActionRecords",
                column: "ReportId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationRules_Kind_Pattern",
                table: "ApplicationRules",
                columns: new[] { "Kind", "Pattern" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OptimizationReports_StartedAt",
                table: "OptimizationReports",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PerformanceSnapshots_Timestamp",
                table: "PerformanceSnapshots",
                column: "Timestamp");

            migrationBuilder.CreateIndex(
                name: "IX_ScanRecords_Timestamp",
                table: "ScanRecords",
                column: "Timestamp");

            migrationBuilder.CreateIndex(
                name: "IX_StartupChanges_Timestamp",
                table: "StartupChanges",
                column: "Timestamp");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActionRecords");

            migrationBuilder.DropTable(
                name: "ApplicationRules");

            migrationBuilder.DropTable(
                name: "InstalledModels");

            migrationBuilder.DropTable(
                name: "PerformanceSnapshots");

            migrationBuilder.DropTable(
                name: "ScanRecords");

            migrationBuilder.DropTable(
                name: "Settings");

            migrationBuilder.DropTable(
                name: "StartupChanges");

            migrationBuilder.DropTable(
                name: "OptimizationReports");
        }
    }
}
