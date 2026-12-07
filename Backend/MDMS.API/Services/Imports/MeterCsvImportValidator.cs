using System.Globalization;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Services.Imports;

public sealed class MeterCsvImportValidator(CsvImportParser parser, MdmsDbContext db)
{
    private static readonly string[] Tariffs = ["Residential", "Commercial", "Industrial"];
    private static readonly string[] Statuses = ["Active", "Pending", "Deactivated"];

    public async Task<IReadOnlyList<MeterImportRow>> ValidateAsync(string content, Guid zoneId, CancellationToken ct)
    {
        var parsed = parser.Parse(content).Where(row => row.Any(value => !string.IsNullOrWhiteSpace(value))).ToArray();
        if (parsed.Length < 2 || parsed.Length > 1001) throw new FormatException("The CSV needs a header and 1 to 1000 meter rows.");
        var headers = parsed[0].Select(value => value.Trim()).ToArray();
        var serial = Find(headers, "serialNumber"); var owner = Find(headers, "ownerEmail");
        var address = Find(headers, "address"); var tariff = Find(headers, "tariffCategory");
        var installed = Find(headers, "installedOn"); var status = Find(headers, "status");
        var zoneColumn = Find(headers, "zone");
        if (new[] { serial, owner, address, tariff, installed, status }.Any(index => index < 0)
            || new[] { serial, owner, address, tariff, installed, status }.Distinct().Count() != 6)
            throw new FormatException("Include distinct serialNumber, ownerEmail, address, tariffCategory, installedOn and status columns.");

        var zone = await db.Zones.AsNoTracking().Where(item => item.Id == zoneId).Select(item => new { item.Id, item.Code }).SingleOrDefaultAsync(ct);
        if (zone is null) throw new InvalidOperationException("The Zone Admin's assigned zone could not be found.");

        var rows = new List<MeterImportRow>(parsed.Length - 1);
        var seenSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < parsed.Length; index++)
        {
            var values = parsed[index];
            var maxRequiredColumn = Math.Max(Math.Max(Math.Max(serial, owner), Math.Max(address, tariff)), Math.Max(installed, status));
            if (values.Count <= maxRequiredColumn)
            {
                rows.Add(new MeterImportRow(index + 1, "", "", "", "", "", "", ["The row is malformed or has missing columns."]));
                continue;
            }
            string Value(int column) => values[column].Trim();
            var serialNumber = Value(serial).ToUpperInvariant();
            var ownerEmail = Value(owner).ToLowerInvariant();
            var meterAddress = Value(address);
            var category = Value(tariff);
            var installedOn = Value(installed);
            var meterStatus = Value(status);
            var errors = new List<string>();

            if (serialNumber.Length is < 2 or > 64) errors.Add("serialNumber is required and must contain 2 to 64 characters.");
            if (serialNumber.Length > 0 && !seenSerials.Add(serialNumber)) errors.Add("serialNumber is duplicated in this file.");
            if (ownerEmail.Length is < 3 or > 320 || !System.Net.Mail.MailAddress.TryCreate(ownerEmail, out _)) errors.Add("ownerEmail must be a valid email address.");
            if (meterAddress.Length is < 5 or > 320) errors.Add("address is required and must contain 5 to 320 characters.");
            if (!ContainsIgnoreCase(Tariffs, category)) errors.Add("tariffCategory must be Residential, Commercial or Industrial.");
            if (!DateOnly.TryParse(installedOn, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) errors.Add("installedOn must be a valid date.");
            else if (date > DateOnly.FromDateTime(DateTime.UtcNow)) errors.Add("installedOn cannot be in the future.");
            if (!ContainsIgnoreCase(Statuses, meterStatus)) errors.Add("status must be Active, Pending or Deactivated.");
            var rowZone = zoneColumn >= 0 && values.Count > zoneColumn ? Value(zoneColumn) : "";
            if (rowZone.Length > 0
                && !rowZone.Equals(zone.Id.ToString(), StringComparison.OrdinalIgnoreCase)
                && !rowZone.Equals(zone.Code, StringComparison.OrdinalIgnoreCase))
                errors.Add("The CSV zone does not match your assigned zone.");

            rows.Add(new MeterImportRow(index + 1, serialNumber, ownerEmail, meterAddress, category, installedOn, meterStatus, errors));
        }

        var serials = rows.Where(row => row.SerialNumber.Length > 0).Select(row => row.SerialNumber).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var existingSerials = (await db.Meters.AsNoTracking().Where(meter => serials.Contains(meter.SerialNumber.ToUpper())).Select(meter => meter.SerialNumber).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var emails = rows.Where(row => row.OwnerEmail.Length > 0).Select(row => row.OwnerEmail).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var owners = await db.Users.AsNoTracking()
            .Where(user => emails.Contains(user.Email.ToLower()))
            .Select(user => new { user.Email, user.Role, user.IsActive, user.ZoneId })
            .ToDictionaryAsync(user => user.Email.ToLower(), StringComparer.OrdinalIgnoreCase, ct);

        return rows.Select(row =>
        {
            var errors = row.Errors.ToList();
            if (existingSerials.Contains(row.SerialNumber)) errors.Add("serialNumber already exists in the database.");
            if (owners.TryGetValue(row.OwnerEmail, out var account))
            {
                if (!account.IsActive || account.Role != UserRole.EndUser) errors.Add("ownerEmail must belong to an active EndUser account.");
                else if (account.ZoneId != zoneId) errors.Add("ownerEmail must belong to a customer in your assigned zone.");
            }
            else if (row.OwnerEmail.Length > 0 && System.Net.Mail.MailAddress.TryCreate(row.OwnerEmail, out _))
            {
                errors.Add("ownerEmail does not match an existing account.");
            }
            return row with { Errors = errors };
        }).ToArray();
    }

    private static int Find(string[] headers, string name) => Array.FindIndex(headers, value => value.Equals(name, StringComparison.OrdinalIgnoreCase));
    private static bool ContainsIgnoreCase(IEnumerable<string> choices, string value) => choices.Contains(value, StringComparer.OrdinalIgnoreCase);
    public static string CanonicalTariff(string value) => Tariffs.First(item => item.Equals(value, StringComparison.OrdinalIgnoreCase));
    public static string CanonicalStatus(string value) => Statuses.First(item => item.Equals(value, StringComparison.OrdinalIgnoreCase));
}
