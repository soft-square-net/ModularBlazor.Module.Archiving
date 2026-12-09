using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class CentralArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "archiving_activity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Kind = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    CollectionId = table.Column<Guid>(type: "char(36)", nullable: true),
                    AssetId = table.Column<Guid>(type: "char(36)", nullable: true),
                    UserId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    UserTenantId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ActingUserId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    AgreementId = table.Column<Guid>(type: "char(36)", nullable: true),
                    RequestId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    Detail = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_activity", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    CollectionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SourceTenantId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    SourceFileId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: false),
                    Sha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    FileName = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Visibility = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    AllowedTenants = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    Licence = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    OriginalsOpen = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Texts = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: true),
                    Credit = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true),
                    Keywords = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    Terms = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    Links = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    Language = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    SourceUnitPath = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    SourcePressId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    DepositedBy = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    DepositedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DepositRule = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    ImportId = table.Column<Guid>(type: "char(36)", nullable: true),
                    StorageItemId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Failure = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    WithdrawnReason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    WithdrawnAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    SearchKey = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_assets", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_collections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    SourceTenantId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    FolderId = table.Column<Guid>(type: "char(36)", nullable: true),
                    DefaultVisibility = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    QuotaBytes = table.Column<long>(type: "bigint", nullable: true),
                    UsedBytes = table.Column<long>(type: "bigint", nullable: false),
                    Assets = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_collections", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_term_mappings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ArchiveKey = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    Name = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    Language = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    SameAs = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    NeedsCuration = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SourceTenants = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_term_mappings", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_activity_AssetId",
                table: "archiving_activity",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_activity_At",
                table: "archiving_activity",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_activity_CollectionId",
                table: "archiving_activity",
                column: "CollectionId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_activity_TenantId",
                table: "archiving_activity",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_assets_DepositedAt",
                table: "archiving_assets",
                column: "DepositedAt");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_assets_TenantId",
                table: "archiving_assets",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_assets_TenantId_CollectionId_SourceFileId_SourceVe~",
                table: "archiving_assets",
                columns: new[] { "TenantId", "CollectionId", "SourceFileId", "SourceVersion", "Sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_archiving_assets_TenantId_State",
                table: "archiving_assets",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_collections_TenantId",
                table: "archiving_collections",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_collections_TenantId_SourceTenantId",
                table: "archiving_collections",
                columns: new[] { "TenantId", "SourceTenantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_archiving_term_mappings_TenantId",
                table: "archiving_term_mappings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_term_mappings_TenantId_ArchiveKey",
                table: "archiving_term_mappings",
                columns: new[] { "TenantId", "ArchiveKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_archiving_term_mappings_TenantId_Kind_NameKey_Language",
                table: "archiving_term_mappings",
                columns: new[] { "TenantId", "Kind", "NameKey", "Language" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "archiving_activity");

            migrationBuilder.DropTable(
                name: "archiving_assets");

            migrationBuilder.DropTable(
                name: "archiving_collections");

            migrationBuilder.DropTable(
                name: "archiving_term_mappings");
        }
    }
}
