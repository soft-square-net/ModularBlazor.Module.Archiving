using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class CentralArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "activity",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    CollectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    UserTenantId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ActingUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    AgreementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Detail = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_activity", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "assets",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CollectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceTenantId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SourceFileId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: false),
                    Sha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Visibility = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AllowedTenants = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Licence = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OriginalsOpen = table.Column<bool>(type: "bit", nullable: false),
                    Texts = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Credit = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Keywords = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Terms = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Links = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Language = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SourceUnitPath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SourcePressId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DepositedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DepositedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DepositRule = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ImportId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StorageItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Failure = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    WithdrawnReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SearchKey = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "collections",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SourceTenantId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FolderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DefaultVisibility = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    QuotaBytes = table.Column<long>(type: "bigint", nullable: true),
                    UsedBytes = table.Column<long>(type: "bigint", nullable: false),
                    Assets = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_collections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "term_mappings",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ArchiveKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SameAs = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    NeedsCuration = table.Column<bool>(type: "bit", nullable: false),
                    SourceTenants = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_term_mappings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_activity_AssetId",
                schema: "archiving",
                table: "activity",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "IX_activity_At",
                schema: "archiving",
                table: "activity",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_activity_CollectionId",
                schema: "archiving",
                table: "activity",
                column: "CollectionId");

            migrationBuilder.CreateIndex(
                name: "IX_activity_TenantId",
                schema: "archiving",
                table: "activity",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_assets_DepositedAt",
                schema: "archiving",
                table: "assets",
                column: "DepositedAt");

            migrationBuilder.CreateIndex(
                name: "IX_assets_TenantId",
                schema: "archiving",
                table: "assets",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_assets_TenantId_CollectionId_SourceFileId_SourceVersion_Sha256",
                schema: "archiving",
                table: "assets",
                columns: new[] { "TenantId", "CollectionId", "SourceFileId", "SourceVersion", "Sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assets_TenantId_State",
                schema: "archiving",
                table: "assets",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_collections_TenantId",
                schema: "archiving",
                table: "collections",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_collections_TenantId_SourceTenantId",
                schema: "archiving",
                table: "collections",
                columns: new[] { "TenantId", "SourceTenantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_term_mappings_TenantId",
                schema: "archiving",
                table: "term_mappings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_term_mappings_TenantId_ArchiveKey",
                schema: "archiving",
                table: "term_mappings",
                columns: new[] { "TenantId", "ArchiveKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_term_mappings_TenantId_Kind_NameKey_Language",
                schema: "archiving",
                table: "term_mappings",
                columns: new[] { "TenantId", "Kind", "NameKey", "Language" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "activity",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "assets",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "collections",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "term_mappings",
                schema: "archiving");
        }
    }
}
