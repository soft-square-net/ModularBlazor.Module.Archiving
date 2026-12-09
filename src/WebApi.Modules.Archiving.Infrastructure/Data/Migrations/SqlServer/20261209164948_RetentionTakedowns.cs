using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class RetentionTakedowns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "asset_withdrawals",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Origin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    By = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_asset_withdrawals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "legal_holds",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Case = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    StorageHoldId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlacedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PlacedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReleasedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_legal_holds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "owner_notices",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SourceFileId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Applied = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_owner_notices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "purge_requests",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerTenantId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    NeedsWorkflow = table.Column<bool>(type: "bit", nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    OwnerApprovedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    OwnerApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CentralApprovedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CentralApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WorkflowApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RejectedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    RejectedReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ExecutedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Failure = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purge_requests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "retention_policies",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CollectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeepYears = table.Column<int>(type: "int", nullable: true),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    SetBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SetAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_retention_policies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_asset_withdrawals_TenantId",
                schema: "archiving",
                table: "asset_withdrawals",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_asset_withdrawals_TenantId_AssetId",
                schema: "archiving",
                table: "asset_withdrawals",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_legal_holds_TenantId",
                schema: "archiving",
                table: "legal_holds",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_legal_holds_TenantId_AssetId",
                schema: "archiving",
                table: "legal_holds",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_owner_notices_TenantId",
                schema: "archiving",
                table: "owner_notices",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_owner_notices_TenantId_State",
                schema: "archiving",
                table: "owner_notices",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_purge_requests_TenantId",
                schema: "archiving",
                table: "purge_requests",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_purge_requests_TenantId_AssetId",
                schema: "archiving",
                table: "purge_requests",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_purge_requests_TenantId_OwnerTenantId",
                schema: "archiving",
                table: "purge_requests",
                columns: new[] { "TenantId", "OwnerTenantId" });

            migrationBuilder.CreateIndex(
                name: "IX_purge_requests_TenantId_State",
                schema: "archiving",
                table: "purge_requests",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_retention_policies_TenantId",
                schema: "archiving",
                table: "retention_policies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_retention_policies_TenantId_CollectionId",
                schema: "archiving",
                table: "retention_policies",
                columns: new[] { "TenantId", "CollectionId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_withdrawals",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "legal_holds",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "owner_notices",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "purge_requests",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "retention_policies",
                schema: "archiving");
        }
    }
}
