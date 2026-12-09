using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class ConnectorDeposits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "central_copies",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    FileName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ImportId = table.Column<Guid>(type: "uuid", nullable: true),
                    LocalItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    FolderId = table.Column<Guid>(type: "uuid", nullable: true),
                    PostId = table.Column<int>(type: "integer", nullable: true),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Failure = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Flagged = table.Column<bool>(type: "boolean", nullable: false),
                    FlagReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    FlaggedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Reviewed = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_central_copies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "connector_log",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ActingUserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Detail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_connector_log", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "deposit_rules",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    FolderId = table.Column<Guid>(type: "uuid", nullable: true),
                    FolderName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    PostKinds = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Licences = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    MaxBytes = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_deposit_rules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sent_deposits",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SourceFileId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "integer", nullable: false),
                    FileName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Rule = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: true),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RequestedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sent_deposits", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_central_copies_TenantId",
                schema: "archiving",
                table: "central_copies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_central_copies_TenantId_AssetId",
                schema: "archiving",
                table: "central_copies",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_central_copies_TenantId_Flagged",
                schema: "archiving",
                table: "central_copies",
                columns: new[] { "TenantId", "Flagged" });

            migrationBuilder.CreateIndex(
                name: "IX_connector_log_TenantId",
                schema: "archiving",
                table: "connector_log",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_connector_log_TenantId_At",
                schema: "archiving",
                table: "connector_log",
                columns: new[] { "TenantId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_deposit_rules_TenantId",
                schema: "archiving",
                table: "deposit_rules",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_deposit_rules_TenantId_Kind",
                schema: "archiving",
                table: "deposit_rules",
                columns: new[] { "TenantId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_sent_deposits_TenantId",
                schema: "archiving",
                table: "sent_deposits",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_sent_deposits_TenantId_SourceFileId_SourceVersion",
                schema: "archiving",
                table: "sent_deposits",
                columns: new[] { "TenantId", "SourceFileId", "SourceVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sent_deposits_TenantId_State",
                schema: "archiving",
                table: "sent_deposits",
                columns: new[] { "TenantId", "State" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "central_copies",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "connector_log",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "deposit_rules",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "sent_deposits",
                schema: "archiving");
        }
    }
}
