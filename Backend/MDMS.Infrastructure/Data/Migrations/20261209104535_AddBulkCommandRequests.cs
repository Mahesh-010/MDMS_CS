using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MDMS.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBulkCommandRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "MeterCommands",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "BulkCommandRequestId",
                table: "MeterCommands",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "ErrorMessage",
                table: "MeterCommands",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BulkCommandRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Command = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TotalCommands = table.Column<int>(type: "integer", nullable: false),
                    SucceededCommands = table.Column<int>(type: "integer", nullable: false),
                    FailedCommands = table.Column<int>(type: "integer", nullable: false),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BulkCommandRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BulkCommandRequests_Users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MeterCommands_BulkCommandRequestId",
                table: "MeterCommands",
                column: "BulkCommandRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_BulkCommandRequests_RequestedAtUtc",
                table: "BulkCommandRequests",
                column: "RequestedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_BulkCommandRequests_RequestedByUserId",
                table: "BulkCommandRequests",
                column: "RequestedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_MeterCommands_BulkCommandRequests_BulkCommandRequestId",
                table: "MeterCommands",
                column: "BulkCommandRequestId",
                principalTable: "BulkCommandRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MeterCommands_BulkCommandRequests_BulkCommandRequestId",
                table: "MeterCommands");

            migrationBuilder.DropTable(
                name: "BulkCommandRequests");

            migrationBuilder.DropIndex(
                name: "IX_MeterCommands_BulkCommandRequestId",
                table: "MeterCommands");

            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "MeterCommands");

            migrationBuilder.DropColumn(
                name: "BulkCommandRequestId",
                table: "MeterCommands");

            migrationBuilder.DropColumn(
                name: "ErrorMessage",
                table: "MeterCommands");
        }
    }
}
