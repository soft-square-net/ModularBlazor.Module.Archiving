using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.PostgreSql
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
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    UserTenantId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ActingUserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AgreementId = table.Column<Guid>(type: "uuid", nullable: true),
                    RequestId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Detail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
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
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceTenantId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceFileId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "integer", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FileName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Visibility = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AllowedTenants = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Licence = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    OriginalsOpen = table.Column<bool>(type: "boolean", nullable: false),
                    Texts = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Credit = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Keywords = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Links = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Language = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    SourceUnitPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SourcePressId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DepositedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DepositedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DepositRule = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ImportId = table.Column<Guid>(type: "uuid", nullable: true),
                    StorageItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    Failure = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    WithdrawnReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SearchKey = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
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
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SourceTenantId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FolderId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefaultVisibility = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    QuotaBytes = table.Column<long>(type: "bigint", nullable: true),
                    UsedBytes = table.Column<long>(type: "bigint", nullable: false),
                    Assets = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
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
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ArchiveKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Language = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SameAs = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    NeedsCuration = table.Column<bool>(type: "boolean", nullable: false),
                    SourceTenants = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                name: "IX_assets_TenantId_CollectionId_SourceFileId_SourceVersion_Sha~",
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
