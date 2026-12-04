using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MDMS.Infrastructure.Data.Migrations;

[DbContext(typeof(MdmsDbContext))]
[Migration("20261204231500_AddImportJobRowResults")]
public sealed class AddImportJobRowResults : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "RowResultsJson", table: "ImportJobs", type: "text", nullable: false, defaultValue: "[]");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "RowResultsJson", table: "ImportJobs");
}
