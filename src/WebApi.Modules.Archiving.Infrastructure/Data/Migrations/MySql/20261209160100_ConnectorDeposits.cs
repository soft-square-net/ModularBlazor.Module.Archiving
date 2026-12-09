using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class ConnectorDeposits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "archiving_central_copies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CollectionId = table.Column<Guid>(type: "char(36)", nullable: true),
                    FileName = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    ImportId = table.Column<Guid>(type: "char(36)", nullable: true),
                    LocalItemId = table.Column<Guid>(type: "char(36)", nullable: true),
                    FolderId = table.Column<Guid>(type: "char(36)", nullable: true),
                    PostId = table.Column<int>(type: "int", nullable: true),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Failure = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Flagged = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    FlagReason = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    FlaggedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Reviewed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CheckedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_central_copies", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_connector_log",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Kind = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    AssetId = table.Column<Guid>(type: "char(36)", nullable: true),
                    UserId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ActingUserId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    Detail = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_connector_log", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_deposit_rules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Enabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    FolderId = table.Column<Guid>(type: "char(36)", nullable: true),
                    FolderName = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true),
                    PostKinds = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Licences = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    MaxBytes = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_deposit_rules", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_sent_deposits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    SourceFileId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    Rule = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: true),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    AssetId = table.Column<Guid>(type: "char(36)", nullable: true),
                    CollectionId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Sha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    RequestedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_sent_deposits", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_central_copies_TenantId",
                table: "archiving_central_copies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_central_copies_TenantId_AssetId",
                table: "archiving_central_copies",
                columns: new[] { "TenantId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_central_copies_TenantId_Flagged",
                table: "archiving_central_copies",
                columns: new[] { "TenantId", "Flagged" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_connector_log_TenantId",
                table: "archiving_connector_log",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_connector_log_TenantId_At",
                table: "archiving_connector_log",
                columns: new[] { "TenantId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_deposit_rules_TenantId",
                table: "archiving_deposit_rules",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_deposit_rules_TenantId_Kind",
                table: "archiving_deposit_rules",
                columns: new[] { "TenantId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_sent_deposits_TenantId",
                table: "archiving_sent_deposits",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_sent_deposits_TenantId_SourceFileId_SourceVersion",
                table: "archiving_sent_deposits",
                columns: new[] { "TenantId", "SourceFileId", "SourceVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_archiving_sent_deposits_TenantId_State",
                table: "archiving_sent_deposits",
                columns: new[] { "TenantId", "State" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "archiving_central_copies");

            migrationBuilder.DropTable(
                name: "archiving_connector_log");

            migrationBuilder.DropTable(
                name: "archiving_deposit_rules");

            migrationBuilder.DropTable(
                name: "archiving_sent_deposits");
        }
    }
}
