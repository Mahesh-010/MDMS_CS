using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MDMS.Infrastructure.Data.Migrations;

[DbContext(typeof(MdmsDbContext))]
[Migration("20261204230000_SeedEnterpriseSettings")]
public sealed class SeedEnterpriseSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            table: "EnterpriseSettings",
            columns: ["Id", "DataRetentionDays", "AutoLogoutMinutes", "AuditLogRetentionDays", "TimeZone", "DefaultLanguage", "Currency", "EmailNotificationsEnabled", "SmsNotificationsEnabled", "UpdatedAtUtc", "ConcurrencyStamp"],
            values: [Guid.Parse("9af20301-27c8-427d-ad57-91c19d847ed1"), 365, 60, 365, "Asia/Kolkata", "en-IN", "INR", true, false, new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero), Guid.Parse("b11dcb81-7db3-4cb9-86e7-7389d149de16")]);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DeleteData(table: "EnterpriseSettings", keyColumn: "Id", keyValue: Guid.Parse("9af20301-27c8-427d-ad57-91c19d847ed1"));
}
