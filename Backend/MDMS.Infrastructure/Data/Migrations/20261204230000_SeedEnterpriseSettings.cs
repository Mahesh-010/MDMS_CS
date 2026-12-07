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
        migrationBuilder.Sql("""
            INSERT INTO "EnterpriseSettings" (
                "Id", "DataRetentionDays", "AutoLogoutMinutes", "AuditLogRetentionDays",
                "TimeZone", "DefaultLanguage", "Currency", "EmailNotificationsEnabled",
                "SmsNotificationsEnabled", "UpdatedAtUtc", "ConcurrencyStamp")
            VALUES (
                '9af20301-27c8-427d-ad57-91c19d847ed1', 365, 60, 365,
                'Asia/Kolkata', 'en-IN', 'INR', TRUE, FALSE,
                '2026-12-04T00:00:00+00:00', 'b11dcb81-7db3-4cb9-86e7-7389d149de16');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DELETE FROM \"EnterpriseSettings\" WHERE \"Id\" = '9af20301-27c8-427d-ad57-91c19d847ed1';");
}
