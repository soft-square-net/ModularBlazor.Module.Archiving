using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class InitialArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_integration_inbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Source = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_integration_inbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_integration_outbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Envelope = table.Column<string>(type: "longtext", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_integration_outbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    PublicId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    PostKind = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    PressId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    PrimaryCategoryId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Categories = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false),
                    UnitPath = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Permalink = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Languages = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    FirstPublishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LastPublishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PostVersion = table.Column<int>(type: "int", nullable: false),
                    Snapshots = table.Column<int>(type: "int", nullable: false),
                    SearchKey = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_records", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "archiving_snapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    RecordId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    PostVersion = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    By = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Event = table.Column<string>(type: "longtext", nullable: false),
                    Body = table.Column<string>(type: "longtext", nullable: true),
                    BodyStatus = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    BodyHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    CapturedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archiving_snapshots", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_integration_inbox_ProcessedAt",
                table: "archiving_integration_inbox",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_integration_outbox_SentAt_OccurredAt",
                table: "archiving_integration_outbox",
                columns: new[] { "SentAt", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_archiving_records_ChangedAt",
                table: "archiving_records",
                column: "ChangedAt");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_records_FirstPublishedAt",
                table: "archiving_records",
                column: "FirstPublishedAt");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_records_TenantId",
                table: "archiving_records",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_records_TenantId_PostId",
                table: "archiving_records",
                columns: new[] { "TenantId", "PostId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_archiving_snapshots_TenantId",
                table: "archiving_snapshots",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_archiving_snapshots_TenantId_RecordId_Number",
                table: "archiving_snapshots",
                columns: new[] { "TenantId", "RecordId", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "archiving_integration_inbox");

            migrationBuilder.DropTable(
                name: "archiving_integration_outbox");

            migrationBuilder.DropTable(
                name: "archiving_records");

            migrationBuilder.DropTable(
                name: "archiving_snapshots");
        }
    }
}
