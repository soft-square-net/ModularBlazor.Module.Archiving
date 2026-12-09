using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class RetentionTakedowns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "archiving_asset_withdrawals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    CollectionId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    Origin = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    By = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    EndedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_asset_withdrawals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "archiving_legal_holds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    CollectionId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    Case = table.Column<string>(type: "NVARCHAR2(100)", maxLength: 100, nullable: false),
                    Reason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    StorageHoldId = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    PlacedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    PlacedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    ReleasedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_legal_holds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "archiving_owner_notices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    SourceFileId = table.Column<string>(type: "NVARCHAR2(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "NUMBER(10)", nullable: true),
                    Reason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    State = table.Column<string>(type: "NVARCHAR2(32)", maxLength: 32, nullable: false),
                    Attempts = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    LastError = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Applied = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_owner_notices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "archiving_purge_requests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    CollectionId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    OwnerTenantId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    FileName = table.Column<string>(type: "NVARCHAR2(300)", maxLength: 300, nullable: false),
                    Size = table.Column<long>(type: "NUMBER(19)", nullable: false),
                    Source = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    State = table.Column<string>(type: "NVARCHAR2(32)", maxLength: 32, nullable: false),
                    NeedsWorkflow = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    RequestedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    OwnerApprovedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    OwnerApprovedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    CentralApprovedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    CentralApprovedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    WorkflowApprovedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    RejectedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    RejectedReason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    ExecutedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Failure = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    Attempts = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_purge_requests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "archiving_retention_policies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    CollectionId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    KeepYears = table.Column<int>(type: "NUMBER(10)", nullable: true),
                    Enabled = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    SetBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    SetAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_retention_policies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_asset_withdrawals_TenantId",
                table: "archiving_asset_withdrawals",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_asset_withdrawals_TenantId_AssetId",
                table: "archiving_asset_withdrawals",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_legal_holds_TenantId",
                table: "archiving_legal_holds",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_legal_holds_TenantId_AssetId",
                table: "archiving_legal_holds",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_owner_notices_TenantId",
                table: "archiving_owner_notices",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_owner_notices_TenantId_State",
                table: "archiving_owner_notices",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_purge_requests_TenantId",
                table: "archiving_purge_requests",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_purge_requests_TenantId_AssetId",
                table: "archiving_purge_requests",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_purge_requests_TenantId_OwnerTenantId",
                table: "archiving_purge_requests",
                columns: new[] { "TenantId", "OwnerTenantId" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_purge_requests_TenantId_State",
                table: "archiving_purge_requests",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_retention_policies_TenantId",
                table: "archiving_retention_policies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_retention_policies_TenantId_CollectionId",
                table: "archiving_retention_policies",
                columns: new[] { "TenantId", "CollectionId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "archiving_asset_withdrawals");

            migrationBuilder.DropTable(
                name: "archiving_legal_holds");

            migrationBuilder.DropTable(
                name: "archiving_owner_notices");

            migrationBuilder.DropTable(
                name: "archiving_purge_requests");

            migrationBuilder.DropTable(
                name: "archiving_retention_policies");
        }
    }
}
