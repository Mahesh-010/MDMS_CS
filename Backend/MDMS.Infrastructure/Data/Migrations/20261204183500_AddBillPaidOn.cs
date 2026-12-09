using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MDMS.Infrastructure.Data;

#nullable disable

namespace MDMS.Infrastructure.Data.Migrations;

[DbContext(typeof(MdmsDbContext))]
[Migration("20261204183500_AddBillPaidOn")]
public sealed class AddBillPaidOn : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(name: "PaidOn", table: "Bills", type: "date", nullable: true);
        migrationBuilder.Sql("UPDATE \"Bills\" SET \"PaidOn\" = \"DueDate\" WHERE \"Status\" = 'Paid' AND \"PaidOn\" IS NULL;");
        migrationBuilder.Sql("UPDATE \"Bills\" SET \"Status\" = 'Pending' WHERE \"Status\" IN ('Due', 'Unpaid');");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("UPDATE \"Bills\" SET \"Status\" = 'Due' WHERE \"Status\" = 'Pending';");
        migrationBuilder.DropColumn(name: "PaidOn", table: "Bills");
    }
}
