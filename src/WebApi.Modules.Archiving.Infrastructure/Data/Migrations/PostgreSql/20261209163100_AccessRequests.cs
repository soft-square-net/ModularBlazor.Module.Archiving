using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class AccessRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "access_requests",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    OwnerTenantId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    RequesterTenantId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    RequesterUserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ActingUserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    RequestedDays = table.Column<int>(type: "integer", nullable: true),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OwnerStep = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CentralStep = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OwnerBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    OwnerAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OwnerNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CentralBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CentralAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CentralNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    GrantedDays = table.Column<int>(type: "integer", nullable: true),
                    ValidFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ValidTo = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    EndReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_requests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "request_commands",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CommandId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Response = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_request_commands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "request_notices",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    FileName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ValidTo = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Open = table.Column<bool>(type: "boolean", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_request_notices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "request_occurrences",
                schema: "archiving",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Event = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_request_occurrences", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_access_requests_TenantId",
                schema: "archiving",
                table: "access_requests",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_access_requests_TenantId_AssetId_RequesterTenantId_State",
                schema: "archiving",
                table: "access_requests",
                columns: new[] { "TenantId", "AssetId", "RequesterTenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_access_requests_TenantId_OwnerTenantId_State",
                schema: "archiving",
                table: "access_requests",
                columns: new[] { "TenantId", "OwnerTenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_access_requests_TenantId_State_CreatedAt",
                schema: "archiving",
                table: "access_requests",
                columns: new[] { "TenantId", "State", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_request_commands_TenantId",
                schema: "archiving",
                table: "request_commands",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_request_commands_TenantId_CommandId",
                schema: "archiving",
                table: "request_commands",
                columns: new[] { "TenantId", "CommandId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_request_notices_TenantId",
                schema: "archiving",
                table: "request_notices",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_request_occurrences_TenantId",
                schema: "archiving",
                table: "request_occurrences",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_request_occurrences_TenantId_RequestId",
                schema: "archiving",
                table: "request_occurrences",
                columns: new[] { "TenantId", "RequestId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "access_requests",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "request_commands",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "request_notices",
                schema: "archiving");

            migrationBuilder.DropTable(
                name: "request_occurrences",
                schema: "archiving");
        }
    }
}
