using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class BackfillJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "archiving_backfill_jobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    State = table.Column<string>(type: "NVARCHAR2(32)", maxLength: 32, nullable: false),
                    CursorPostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    IncludeFolders = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    FoldersDone = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    Posts = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Files = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Queued = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Sent = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Waiting = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Refused = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Skipped = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    LastError = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: true),
                    StartedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_backfill_jobs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_backfill_jobs_TenantId",
                table: "archiving_backfill_jobs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_backfill_jobs_TenantId_State",
                table: "archiving_backfill_jobs",
                columns: new[] { "TenantId", "State" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "archiving_backfill_jobs");
        }
    }
}
